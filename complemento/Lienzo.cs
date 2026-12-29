using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>
    /// Las hojas en vertical, con desplazamiento y zoom. De cada hoja a la vista hay una imagen entera
    /// (la «base») y, si el zoom pide más píxeles de los razonables, otra solo de lo que se ve (el
    /// «detalle»). Mientras llega la nueva se estira la anterior: nunca se espera al motor.
    /// </summary>
    internal sealed partial class Lienzo : FrameworkElement
    {
        private const double Borde = 8;
        private const double AnchoBarra = 20;
        private const double MaxBase = 4e6; // píxeles
        private const int MaxBases = 14;
        private const double MaxZoom = 100; // unidades de pantalla por punto

        private enum Ajuste { Ninguno, Hoja, Ancho }

        private sealed class Trabajo
        {
            public int N;
            public double Z;
            public int X, Y, W, H;
            public bool Detalle;
            public double Ppp;
            public BitmapSource Imagen;
        }

        private readonly Documento _doc;
        private readonly BlockingCollection<Trabajo> _cola = new BlockingCollection<Trabajo>();
        private readonly Dictionary<int, Trabajo> _bases = new Dictionary<int, Trabajo>();
        private readonly Dictionary<int, Trabajo> _detalles = new Dictionary<int, Trabajo>();
        private readonly HashSet<int> _fallos = new HashSet<int>();
        private readonly Pen _marco;

        private Size[] _tam; // en puntos; null hasta que se han medido las hojas
        private double[] _arriba;
        private double _ancho, _alto;
        private double _s = 1; // unidades de pantalla por punto
        private double _ox, _oy; // esquina de la vista, en unidades de pantalla
        private Ajuste _ajuste = Ajuste.Hoja;
        private bool _ocupado, _cerrado, _lista;
        private int _actual;
        private Point? _agarre;

        /// <summary>Con varias hojas: la rueda amplía (true) o recorre las hojas (false). Ctrl hace lo contrario.</summary>
        public bool RuedaAmplia = true;

        /// <summary>Ha cambiado la hoja actual.</summary>
        public event Action HojaCambiada;
        /// <summary>Ha cambiado la posición o el zoom.</summary>
        public event Action VistaCambiada;
        /// <summary>Ya se ve la primera hoja (o se sabe que no se puede dibujar).</summary>
        public event Action Lista;

        public Lienzo(Documento doc)
        {
            _doc = doc.Tomar();
            ClipToBounds = true;
            Cursor = Cursors.Hand;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            _marco = new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)), 1);
            _marco.Freeze();
            Documento.Hilo("pintar", ThreadPriority.Normal, Pintor);
        }

        public int Actual { get { return _actual; } }
        public double X { get { return _ox; } }
        public double Y { get { return _oy; } }
        public double AnchoTotal { get { return _ancho * _s; } }
        public double AltoTotal { get { return _alto * _s; } }

        public void Cerrar()
        {
            if (_cerrado)
                return;
            _cerrado = true;
            _cola.CompleteAdding();
            _bases.Clear();
            _detalles.Clear();
        }

        // ------------------------------------------------------------------ hilo del motor

        private void Pintor()
        {
            try
            {
                var tam = new Size[_doc.Paginas];
                for (int i = 0; i < tam.Length && !_cola.IsAddingCompleted; i++)
                    tam[i] = _doc.Tam(i);
                Dispatcher.BeginInvoke(new Action(() => Medido(tam)));

                foreach (Trabajo t in _cola.GetConsumingEnumerable())
                {
                    if (_cola.IsAddingCompleted)
                        break;
                    try
                    {
                        t.Imagen = _doc.Pintar(t.N, t.Z, t.X, t.Y, t.W, t.H, t.Ppp, false);
                    }
                    catch (Exception)
                    {
                        t.Imagen = null; // sin memoria: se trata como hoja que no se puede dibujar
                    }
                    Trabajo hecho = t;
                    Dispatcher.BeginInvoke(new Action(() => Terminado(hecho)));
                }
            }
            finally
            {
                _doc.Soltar();
                // QuickLook se queda residente: que no retenga las imágenes del PDF ya cerrado.
                GC.Collect();
            }
        }

        private void Medido(Size[] tam)
        {
            if (_cerrado)
                return;
            _ancho = tam.Max(t => t.Width);
            double hueco = Math.Max(12, _ancho * 0.015);
            _arriba = new double[tam.Length];
            double y = 0;
            for (int i = 0; i < tam.Length; i++)
            {
                _arriba[i] = y;
                y += tam[i].Height + hueco;
            }
            _alto = y - hueco;
            _tam = tam;
            Reajustar();
        }

        private void Terminado(Trabajo t)
        {
            if (_cerrado)
                return;
            _ocupado = false;
            if (t.Imagen == null)
                _fallos.Add(t.N);
            else if (t.Detalle)
                _detalles[t.N] = t;
            else
                _bases[t.N] = t;

            while (_bases.Count > MaxBases)
                _bases.Remove(_bases.Keys.OrderByDescending(n => Math.Abs(n - _actual)).First());

            if (!_lista)
            {
                _lista = true;
                if (Lista != null)
                    Lista();
            }
            InvalidateVisual();
            Siguiente();
        }

        // ------------------------------------------------------------------ qué falta por pintar

        private double Pixeles { get { return VisualTreeHelper.GetDpi(this).DpiScaleX; } }

        private bool Preparado { get { return _tam != null && !_cerrado && ActualWidth > 0 && ActualHeight > 0; } }

        /// <summary>Esquina de la hoja en la vista, cuadrada al píxel para que la imagen salga nítida.</summary>
        private Point Esquina(int n, double d)
        {
            double x = (_ancho - _tam[n].Width) / 2 * _s - _ox;
            double y = _arriba[n] * _s - _oy;
            return new Point(Math.Round(x * d) / d, Math.Round(y * d) / d);
        }

        private int HojaEn(double y)
        {
            int i = Array.BinarySearch(_arriba, y / _s);
            return Math.Max(0, i >= 0 ? i : ~i - 1);
        }

        private void Visibles(out int primera, out int ultima)
        {
            primera = HojaEn(_oy);
            ultima = Math.Max(primera, HojaEn(_oy + ActualHeight));
        }

        private static int Lado(double puntos, double z)
        {
            return Math.Max(1, (int)Math.Ceiling(puntos * z - 1e-6));
        }

        /// <summary>
        /// Encarga lo más urgente. Solo hay un encargo a la vez y se decide al acabar el anterior, así que
        /// siempre corresponde a lo que se está viendo ahora.
        /// </summary>
        private void Siguiente()
        {
            if (_ocupado || !Preparado)
                return;
            Trabajo t = Falta();
            if (t == null)
                return;
            t.Ppp = 96 * Pixeles;
            _ocupado = true;
            _cola.Add(t);
        }

        private Trabajo Falta()
        {
            double d = Pixeles, z = _s * d;
            int a, b;
            Visibles(out a, out b);
            foreach (int n in _detalles.Keys.Where(k => k < a || k > b).ToArray())
                _detalles.Remove(n);

            List<int> hojas = Enumerable.Range(a, b - a + 1).Where(n => !_fallos.Contains(n))
                .OrderBy(n => Math.Abs(n - _actual)).ToList();

            foreach (int n in hojas)
                if (!_bases.ContainsKey(n))
                    return Base(n, z);

            foreach (int n in hojas)
            {
                Trabajo hay = _bases[n];
                double zb = ZoomBase(n, z);
                if (zb == z || hay.Z < zb / 2)
                {
                    if (hay.Z != zb)
                        return Base(n, z);
                    continue;
                }
                if (z <= hay.Z)
                    continue;
                Trabajo det = Detalle(n, z, d);
                if (det != null)
                    return det;
            }

            foreach (int n in new[] { b + 1, a - 1 })
                if (n >= 0 && n < _tam.Length && !_fallos.Contains(n) && !_bases.ContainsKey(n))
                    return Base(n, z);
            return null;
        }

        private double ZoomBase(int n, double z)
        {
            return Math.Min(z, Math.Sqrt(MaxBase / (_tam[n].Width * _tam[n].Height)));
        }

        private Trabajo Base(int n, double z)
        {
            double zb = ZoomBase(n, z);
            return new Trabajo { N = n, Z = zb, W = Lado(_tam[n].Width, zb), H = Lado(_tam[n].Height, zb) };
        }

        /// <summary>Lo que se ve de la hoja a su zoom exacto, con algo de margen; null si ya está pintado.</summary>
        private Trabajo Detalle(int n, double z, double d)
        {
            Point e = Esquina(n, d);
            int w = Lado(_tam[n].Width, z), h = Lado(_tam[n].Height, z);
            double vw = ActualWidth * d, vh = ActualHeight * d;
            int x0 = (int)Math.Max(0, Math.Floor(-e.X * d)), y0 = (int)Math.Max(0, Math.Floor(-e.Y * d));
            int x1 = (int)Math.Min(w, Math.Ceiling(vw - e.X * d)), y1 = (int)Math.Min(h, Math.Ceiling(vh - e.Y * d));
            if (x1 <= x0 || y1 <= y0)
                return null;
            Trabajo hay;
            if (_detalles.TryGetValue(n, out hay) && hay.Z == z && hay.X <= x0 && hay.Y <= y0
                && hay.X + hay.W >= x1 && hay.Y + hay.H >= y1)
                return null;
            int mx = (int)(vw * 0.15), my = (int)(vh * 0.15);
            x0 = Math.Max(0, x0 - mx);
            y0 = Math.Max(0, y0 - my);
            x1 = Math.Min(w, x1 + mx);
            y1 = Math.Min(h, y1 + my);
            return new Trabajo { N = n, Z = z, X = x0, Y = y0, W = x1 - x0, H = y1 - y0, Detalle = true };
        }

        // ------------------------------------------------------------------ dibujo

        protected override void OnRender(DrawingContext dc)
        {
            // Fondo invisible: sin él, el ratón no se notaría fuera de las hojas.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (!Preparado)
                return;
            double d = Pixeles, z = _s * d;
            int a, b;
            Visibles(out a, out b);
            for (int n = a; n <= b; n++)
            {
                Point e = Esquina(n, d);
                var hoja = new Rect(e.X, e.Y, Lado(_tam[n].Width, z) / d, Lado(_tam[n].Height, z) / d);
                dc.DrawRectangle(Brushes.White, _marco, hoja);
                Trabajo t;
                double zb = 0;
                if (_bases.TryGetValue(n, out t))
                {
                    dc.DrawImage(t.Imagen, hoja);
                    zb = t.Z;
                }
                if (zb < z && _detalles.TryGetValue(n, out t) && t.Z > zb)
                {
                    double k = z / t.Z / d;
                    dc.DrawImage(t.Imagen, new Rect(e.X + t.X * k, e.Y + t.Y * k, t.W * k, t.H * k));
                }
                if (zb != 0)
                    PedirTexto(n);
                DibujarSeleccion(dc, n, e);
                if (zb == 0 && _fallos.Contains(n))
                {
#pragma warning disable 618
                    var texto = new FormattedText(Textos.HojaIlegible, CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, Brushes.Gray);
#pragma warning restore 618
                    texto.MaxTextWidth = Math.Max(1, hoja.Width - 16);
                    texto.TextAlignment = TextAlignment.Center;
                    dc.DrawText(texto, new Point(hoja.X + 8, hoja.Y + hoja.Height / 2 - 10));
                }
            }
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            Reajustar();
        }

        protected override void OnDpiChanged(DpiScale antes, DpiScale ahora)
        {
            base.OnDpiChanged(antes, ahora);
            InvalidateVisual();
            Siguiente();
        }

        // ------------------------------------------------------------------ moverse

        private double Encajar(double o, double total, double vista)
        {
            if (total + 2 * Borde <= vista)
                return (total - vista) / 2;
            return Math.Max(-Borde, Math.Min(o, total - vista + Borde));
        }

        /// <param name="hoja">La hoja a la que se ha ido expresamente; si no, la del centro de la vista.</param>
        private void Actualizar(int hoja = -1)
        {
            _ox = Encajar(_ox, AnchoTotal, ActualWidth);
            _oy = Encajar(_oy, AltoTotal, ActualHeight);
            // Con el zoom alejado, las primeras y las últimas hojas no pueden llegar al centro.
            int n = hoja >= 0 ? hoja : HojaEn(_oy + ActualHeight / 2);
            bool cambia = n != _actual;
            _actual = n;
            InvalidateVisual();
            if (VistaCambiada != null)
                VistaCambiada();
            if (cambia && HojaCambiada != null)
                HojaCambiada();
            Siguiente();
        }

        private double Escala(Ajuste a)
        {
            Size t = _tam[_actual];
            // Con varias hojas siempre está la barra vertical: que no tape el borde de la hoja.
            double lados = _tam.Length > 1 ? 2 * AnchoBarra : 2 * Borde;
            double ancho = Math.Max(1, ActualWidth - lados) / t.Width;
            return a == Ajuste.Ancho ? ancho : Math.Min(ancho, Math.Max(1, ActualHeight - 2 * Borde) / t.Height);
        }

        /// <summary>Tras medir las hojas o cambiar el tamaño de la ventana.</summary>
        private void Reajustar()
        {
            if (!Preparado)
                return;
            if (_ajuste == Ajuste.Hoja)
                AjustarHoja();
            else if (_ajuste == Ajuste.Ancho)
                AjustarAncho(ActualHeight / 2);
            else
                Actualizar();
        }

        public void AjustarHoja()
        {
            if (!Preparado)
                return;
            _ajuste = Ajuste.Hoja;
            _s = Escala(_ajuste);
            IrA(_actual);
        }

        private void AjustarAncho(double y)
        {
            Zoom(Escala(Ajuste.Ancho) / _s, new Point(ActualWidth / 2, y));
            _ajuste = Ajuste.Ancho;
        }

        public void IrA(int n)
        {
            if (!Preparado)
                return;
            n = Math.Max(0, Math.Min(n, _tam.Length - 1));
            _oy = _arriba[n] * _s - Math.Max(Borde, (ActualHeight - _tam[n].Height * _s) / 2);
            Actualizar(n);
        }

        public void MoverA(double x, double y)
        {
            if (!Preparado)
                return;
            _ox = x;
            _oy = y;
            Actualizar();
        }

        /// <summary>Amplía dejando quieto el punto p de la vista.</summary>
        public void Zoom(double k, Point p)
        {
            if (!Preparado)
                return;
            double min = Math.Min(0.05, Escala(Ajuste.Hoja) / 2);
            double s = Math.Max(min, Math.Min(_s * k, MaxZoom));
            k = s / _s;
            _s = s;
            _ajuste = Ajuste.Ninguno;
            MoverA((_ox + p.X) * k - p.X, (_oy + p.Y) * k - p.Y);
        }

        public void ZoomCentrado(double k)
        {
            Zoom(k, new Point(ActualWidth / 2, ActualHeight / 2));
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (!Preparado)
                return;
            // Con una sola hoja (un plano) la rueda siempre amplía: no hay nada que recorrer.
            bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (_tam.Length > 1 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                MoverA(_ox - e.Delta, _oy);
            else if (_tam.Length == 1 || RuedaAmplia != control)
                Zoom(Math.Pow(1.25, e.Delta / 120.0), e.GetPosition(this));
            else
                MoverA(_ox, _oy - e.Delta);
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (Preparado && e.ChangedButton == MouseButton.Right)
            {
                e.Handled = true;
                MenuCopiar();
                return;
            }
            if (!Preparado || (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Middle))
                return;
            e.Handled = true;
            if (e.ChangedButton == MouseButton.Left)
            {
                if (PulsarTexto(e))
                    return;
                QuitarSeleccion();
            }
            if (e.ClickCount == 2)
            {
                if (_ajuste == Ajuste.Hoja)
                    AjustarAncho(e.GetPosition(this).Y);
                else
                    AjustarHoja();
                return;
            }
            _agarre = e.GetPosition(this);
            CaptureMouse();
            Cursor = Cursors.SizeAll;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_marcando)
            {
                ArrastrarSeleccion();
                return;
            }
            if (_agarre == null)
            {
                int hoja;
                if (Preparado)
                    Cursor = LetraBajo(e.GetPosition(this), out hoja) >= 0 ? Cursors.IBeam : Cursors.Hand;
                return;
            }
            Point p = e.GetPosition(this);
            Point a = _agarre.Value;
            _agarre = p;
            MoverA(_ox + a.X - p.X, _oy + a.Y - p.Y);
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            if (_agarre != null || _marcando)
                ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            _agarre = null;
            SoltarSeleccion();
            Cursor = Cursors.Hand;
        }
    }
}
