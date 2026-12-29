using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>Las letras de una hoja y dónde está cada una, en puntos desde su esquina de arriba.</summary>
    internal sealed class TextoHoja
    {
        public static readonly TextoHoja Vacio = new TextoHoja(new uint[0], new float[0]);

        private readonly uint[] _letras; // código y línea
        private readonly float[] _cajas; // x0, y0, x1, y1, dirección x, dirección y

        public readonly int Total;

        public TextoHoja(uint[] letras, float[] cajas)
        {
            _letras = letras;
            _cajas = cajas;
            Total = letras.Length / 2;
        }

        private uint Codigo(int i) { return _letras[2 * i]; }
        private uint Linea(int i) { return _letras[2 * i + 1]; }

        private Rect Caja(int i)
        {
            int k = 6 * i;
            return new Rect(new Point(_cajas[k], _cajas[k + 1]), new Point(_cajas[k + 2], _cajas[k + 3]));
        }

        /// <summary>La letra bajo el punto (con un margen), o -1.</summary>
        public int Bajo(Point p, double margen)
        {
            for (int i = 0; i < Total; i++)
            {
                if (Codigo(i) == '\n')
                    continue;
                Rect r = Caja(i);
                r.Inflate(margen, margen);
                if (r.Contains(p))
                    return i;
            }
            return -1;
        }

        /// <summary>El hueco entre letras (0 a Total) más cercano al punto.</summary>
        public int Hueco(Point p)
        {
            int mejor = -1;
            double distancia = double.MaxValue;
            for (int i = 0; i < Total; i++)
            {
                if (Codigo(i) == '\n')
                    continue;
                Rect r = Caja(i);
                double dx = Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right));
                double dy = Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom));
                // La distancia vertical pesa más: se prefiere la misma línea.
                double d = dx + dy * 3;
                if (d < distancia)
                {
                    distancia = d;
                    mejor = i;
                    if (d == 0)
                        break;
                }
            }
            if (mejor < 0)
                return 0;
            Rect c = Caja(mejor);
            double despues = (p.X - (c.Left + c.Width / 2)) * _cajas[6 * mejor + 4]
                + (p.Y - (c.Top + c.Height / 2)) * _cajas[6 * mejor + 5];
            return despues > 0 ? mejor + 1 : mejor;
        }

        private bool DePalabra(int i)
        {
            return Codigo(i) <= 0xFFFF && (char.IsLetterOrDigit((char)Codigo(i)) || Codigo(i) == '_');
        }

        public void Palabra(int i, out int a, out int b)
        {
            a = i;
            b = i + 1;
            if (!DePalabra(i))
                return;
            while (a > 0 && Linea(a - 1) == Linea(i) && DePalabra(a - 1))
                a--;
            while (b < Total && Linea(b) == Linea(i) && DePalabra(b))
                b++;
        }

        public void Renglon(int i, out int a, out int b)
        {
            a = i;
            b = i + 1;
            while (a > 0 && Linea(a - 1) == Linea(i))
                a--;
            while (b < Total && Linea(b) == Linea(i) && Codigo(b) != '\n')
                b++;
        }

        /// <summary>Un rectángulo por cada tramo de línea entre los huecos a y b.</summary>
        public IEnumerable<Rect> Tramos(int a, int b)
        {
            Rect tramo = Rect.Empty;
            uint linea = 0;
            for (int i = Math.Max(0, a); i < Math.Min(b, Total); i++)
            {
                if (Codigo(i) == '\n')
                    continue;
                if (!tramo.IsEmpty && Linea(i) != linea)
                {
                    yield return tramo;
                    tramo = Rect.Empty;
                }
                linea = Linea(i);
                tramo.Union(Caja(i));
            }
            if (!tramo.IsEmpty)
                yield return tramo;
        }

        public void Copiar(StringBuilder s, int a, int b)
        {
            var linea = new StringBuilder();
            for (int i = Math.Max(0, a); i < Math.Min(b, Total); i++)
            {
                uint c = Codigo(i);
                if (c == '\n')
                {
                    s.AppendLine(linea.ToString().TrimEnd());
                    linea.Length = 0;
                }
                else if (c > 0xFFFF && c <= 0x10FFFF)
                    linea.Append(char.ConvertFromUtf32((int)c));
                else if (c >= 32 || c == '\t')
                    linea.Append((char)c);
            }
            s.Append(linea.ToString().TrimEnd());
        }
    }

    /// <summary>Un punto del texto: la hoja y el hueco entre letras.</summary>
    internal struct Marca
    {
        public int Hoja, Hueco;

        public Marca(int hoja, int hueco)
        {
            Hoja = hoja;
            Hueco = hueco;
        }

        public bool Antes(Marca o) { return Hoja < o.Hoja || (Hoja == o.Hoja && Hueco < o.Hueco); }
    }

    /// <summary>
    /// Seleccionar y copiar. Arrastrar sobre el texto lo selecciona; sobre lo demás, mueve la hoja.
    /// </summary>
    internal sealed partial class Lienzo
    {
        private static readonly Brush ColorSeleccion = Congelado(Color.FromArgb(0x55, 0x2F, 0x7D, 0xE1));

        private readonly Dictionary<int, TextoHoja> _textos = new Dictionary<int, TextoHoja>();
        private readonly HashSet<int> _textosPedidos = new HashSet<int>();
        private Marca? _ancla, _punta;
        private bool _marcando;
        private DispatcherTimer _arrastre;

        private static Brush Congelado(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private bool HaySeleccion
        {
            get { return _ancla != null && _punta != null && (_ancla.Value.Antes(_punta.Value) || _punta.Value.Antes(_ancla.Value)); }
        }

        /// <summary>Pide en otro hilo el texto de una hoja que se está viendo.</summary>
        private void PedirTexto(int n)
        {
            if (_cerrado || _textos.ContainsKey(n) || !_textosPedidos.Add(n))
                return;
            Documento doc = _doc.Tomar();
            Documento.Hilo("texto", ThreadPriority.BelowNormal, () =>
            {
                TextoHoja t;
                try { t = doc.Texto(n); }
                catch (Exception) { t = TextoHoja.Vacio; }
                finally { doc.Soltar(); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_cerrado)
                        _textos[n] = t;
                }));
            });
        }

        /// <summary>El texto de las hojas [a, b], esperando por el que falte.</summary>
        private void LeerTextos(int a, int b)
        {
            var faltan = Enumerable.Range(a, b - a + 1).Where(n => !_textos.ContainsKey(n)).ToArray();
            if (faltan.Length == 0)
                return;
            var leidos = new TextoHoja[faltan.Length];
            Documento.Hilo("copiar", ThreadPriority.Normal, () =>
            {
                for (int i = 0; i < faltan.Length; i++)
                {
                    try { leidos[i] = _doc.Texto(faltan[i]); }
                    catch (Exception) { leidos[i] = TextoHoja.Vacio; }
                }
            }).Join();
            for (int i = 0; i < faltan.Length; i++)
                _textos[faltan[i]] = leidos[i];
        }

        /// <summary>La hoja en la que cae (o la más cercana a) un punto de la vista, y el punto en ella.</summary>
        private int HojaBajo(Point p, out Point enHoja)
        {
            double d = Pixeles;
            int n = HojaEn(_oy + p.Y);
            if (n + 1 < _tam.Length && (_oy + p.Y) > (_arriba[n] + _tam[n].Height) * _s)
                n++;
            Point e = Esquina(n, d);
            enHoja = new Point((p.X - e.X) / _s, (p.Y - e.Y) / _s);
            return n;
        }

        /// <summary>La letra que hay bajo el ratón, o -1.</summary>
        private int LetraBajo(Point p, out int hoja)
        {
            Point q;
            hoja = HojaBajo(p, out q);
            TextoHoja t;
            if (!_textos.TryGetValue(hoja, out t))
            {
                PedirTexto(hoja);
                return -1;
            }
            return t.Bajo(q, 2 / _s);
        }

        private Marca MarcaEn(Point p)
        {
            Point q;
            int n = HojaBajo(p, out q);
            LeerTextos(n, n);
            return new Marca(n, _textos[n].Hueco(q));
        }

        /// <summary>Empieza una selección si se ha pulsado sobre texto.</summary>
        private bool PulsarTexto(MouseButtonEventArgs e)
        {
            Point p = e.GetPosition(this);
            int hoja;
            int i = LetraBajo(p, out hoja);
            bool mayus = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (i < 0 && !(mayus && _ancla != null))
                return false;
            if (i >= 0 && e.ClickCount > 1)
            {
                int a, b;
                if (e.ClickCount == 2)
                    _textos[hoja].Palabra(i, out a, out b);
                else
                    _textos[hoja].Renglon(i, out a, out b);
                _ancla = new Marca(hoja, a);
                _punta = new Marca(hoja, b);
                InvalidateVisual();
                return true;
            }
            Marca m = MarcaEn(p);
            if (!mayus || _ancla == null)
                _ancla = m;
            _punta = m;
            _marcando = true;
            CaptureMouse();
            Cursor = Cursors.IBeam;
            InvalidateVisual();
            return true;
        }

        private void ArrastrarSeleccion()
        {
            if (!_marcando || !Preparado)
                return;
            Point p = Mouse.GetPosition(this);
            // Fuera de la vista, la hoja se va moviendo sola.
            double dx = p.X < 0 ? p.X : p.X > ActualWidth ? p.X - ActualWidth : 0;
            double dy = p.Y < 0 ? p.Y : p.Y > ActualHeight ? p.Y - ActualHeight : 0;
            if (dx != 0 || dy != 0)
            {
                MoverA(_ox + dx / 2, _oy + dy / 2);
                if (_arrastre == null)
                {
                    _arrastre = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                    _arrastre.Tick += (s, e) => ArrastrarSeleccion();
                }
                _arrastre.Start();
            }
            else if (_arrastre != null)
                _arrastre.Stop();
            _punta = MarcaEn(p);
            InvalidateVisual();
        }

        private void SoltarSeleccion()
        {
            _marcando = false;
            if (_arrastre != null)
                _arrastre.Stop();
        }

        private void QuitarSeleccion()
        {
            if (_ancla == null)
                return;
            _ancla = _punta = null;
            InvalidateVisual();
        }

        private void Extremos(out Marca a, out Marca b)
        {
            a = _ancla.Value;
            b = _punta.Value;
            if (b.Antes(a))
            {
                Marca x = a;
                a = b;
                b = x;
            }
        }

        private void DibujarSeleccion(DrawingContext dc, int n, Point esquina)
        {
            TextoHoja t;
            if (!HaySeleccion || !_textos.TryGetValue(n, out t))
                return;
            Marca a, b;
            Extremos(out a, out b);
            if (n < a.Hoja || n > b.Hoja)
                return;
            foreach (Rect r in t.Tramos(n == a.Hoja ? a.Hueco : 0, n == b.Hoja ? b.Hueco : t.Total))
                dc.DrawRectangle(ColorSeleccion, null,
                    new Rect(esquina.X + r.X * _s, esquina.Y + r.Y * _s, r.Width * _s, r.Height * _s));
        }

        public void SeleccionarTodo()
        {
            if (!Preparado)
                return;
            LeerTextos(0, _tam.Length - 1);
            _ancla = new Marca(0, 0);
            _punta = new Marca(_tam.Length - 1, _textos[_tam.Length - 1].Total);
            InvalidateVisual();
        }

        public string TextoSeleccionado()
        {
            if (!Preparado || !HaySeleccion)
                return "";
            Marca a, b;
            Extremos(out a, out b);
            LeerTextos(a.Hoja, b.Hoja);
            var s = new StringBuilder();
            for (int n = a.Hoja; n <= b.Hoja; n++)
            {
                if (n > a.Hoja)
                    s.AppendLine();
                TextoHoja t = _textos[n];
                t.Copiar(s, n == a.Hoja ? a.Hueco : 0, n == b.Hoja ? b.Hueco : t.Total);
            }
            return s.ToString();
        }

        public void Copiar()
        {
            string s = TextoSeleccionado();
            if (s.Length == 0)
                return;
            try { Clipboard.SetDataObject(s, true); }
            catch (System.Runtime.InteropServices.ExternalException) { } // otro programa tiene el portapapeles
        }

        private void MenuCopiar()
        {
            var es = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";
            var menu = new ContextMenu { PlacementTarget = this };
            var copiar = new MenuItem { Header = es ? "Copiar" : "Copy", InputGestureText = "Ctrl+C", IsEnabled = HaySeleccion };
            copiar.Click += (s, e) => Copiar();
            var todo = new MenuItem { Header = es ? "Seleccionar todo" : "Select all", InputGestureText = "Ctrl+A" };
            todo.Click += (s, e) => SeleccionarTodo();
            menu.Items.Add(copiar);
            menu.Items.Add(todo);
            menu.IsOpen = true;
        }
    }
}
