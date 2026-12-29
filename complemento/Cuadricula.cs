using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>
    /// Una hoja de cálculo. Solo dibuja las celdas que se ven, y guarda sus textos ya compuestos
    /// mientras no cambie la escala. Las medidas del modelo van en píxeles al 100 %.
    /// </summary>
    internal sealed class Cuadricula : FrameworkElement
    {
        private sealed class TextoCelda
        {
            public Drawing D, D2; // D2: lo que va a la derecha del relleno
            public double W, H, W2;
            public Lado Lado;
            public bool Desborda;
        }

        private struct Puesta
        {
            public TextoCelda T;
            public Point P;
            public Rect Hueco;
            public bool Recortar;
        }

        private static readonly Brush FondoCabecera = Liso(0xF3, 0xF3, 0xF3), FondoCabeceraSel = Liso(0xCF, 0xE5, 0xD8), TintaCabecera = Liso(0x44, 0x44, 0x44);
        private static readonly Brush Raya = Liso(0xD9, 0xD9, 0xD9), RayaCabecera = Liso(0xC4, 0xC4, 0xC4), RayaFija = Liso(0x90, 0x90, 0x90);
        private static readonly Brush Verde = Liso(0x10, 0x7C, 0x41), Velo = new SolidColorBrush(Color.FromArgb(0x22, 0x10, 0x7C, 0x41));
        private static readonly Typeface LetraCabecera = new Typeface("Segoe UI");
        private const int MaxTextos = 20000;

        private readonly Libro _libro;
        private readonly Hoja _hoja;
        private readonly List<Fila> _filas = new List<Fila>();
        private double[] _cx;
        private int[] _estiloCol;
        private bool _conCols;
        private double _altoDef, _z = 1, _ppp = 1, _x, _y;
        private int _ultF = 1, _ultC = 1, _fijasF, _fijasC;
        private bool _completa;
        private readonly Dictionary<long, TextoCelda> _textos = new Dictionary<long, TextoCelda>();
        private readonly Dictionary<string, FormattedText> _cabeceras = new Dictionary<string, FormattedText>();
        private readonly Dictionary<Color, Brush> _brochas = new Dictionary<Color, Brush>();

        // Selección: la celda activa y la esquina opuesta.
        private int _f = 1, _c = 1, _f2 = 1, _c2 = 1;
        private bool _arrastra;

        public event Action VistaCambiada, SeleccionCambiada, Completada;

        static Cuadricula()
        {
            Velo.Freeze();
        }

        public Cuadricula(Libro libro, Hoja hoja)
        {
            _libro = libro;
            _hoja = hoja;
            ClipToBounds = true;
            Cursor = Cursors.Cross;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            _libro.Pedir(hoja);
            _hoja.Seguir(() => Dispatcher.BeginInvoke(new Action(Recoger)));
            Recoger();
        }

        private static Brush Liso(byte r, byte g, byte b)
        {
            var s = new SolidColorBrush(Color.FromRgb(r, g, b));
            s.Freeze();
            return s;
        }

        private Brush Brocha(Color c)
        {
            Brush b;
            if (!_brochas.TryGetValue(c, out b))
            {
                b = new SolidColorBrush(c);
                b.Freeze();
                _brochas[c] = b;
            }
            return b;
        }

        // ------------------------------------------------------------ datos

        private void Recoger()
        {
            bool completa;
            List<List<Fila>> lotes = _hoja.Recoger(out completa);
            if (lotes.Count == 0 && !completa)
                return;
            if (!_conCols)
                PonerColumnas();
            foreach (List<Fila> l in lotes)
                foreach (Fila f in l)
                    Anadir(f);
            if (completa && !_completa)
            {
                _completa = true;
                foreach (Rango r in _hoja.Unidas)
                    if (r.F2 < Hoja.MaxFila && r.C2 < Hoja.MaxCol) { _ultF = Math.Max(_ultF, r.F2); _ultC = Math.Max(_ultC, r.C2); }
                foreach (Dibujo d in _hoja.Dibujos)
                {
                    Rect r = SitioDe(d);
                    _ultF = Math.Max(_ultF, FilaEn(r.Bottom));
                    _ultC = Math.Max(_ultC, ColEn(r.Right));
                }
                _textos.Clear();
                if (Completada != null) Completada();
                if (SeleccionCambiada != null) SeleccionCambiada();
            }
            Avisar();
        }

        private void PonerColumnas()
        {
            _conCols = true;
            _altoDef = _hoja.FilasOcultas ? 0 : _hoja.AltoDefecto;
            _fijasF = _hoja.FijasF;
            _fijasC = _hoja.FijasC;
            _z = _hoja.Zoom;
            var anchos = Enumerable.Repeat(_hoja.AnchoDefecto, Hoja.MaxCol + 1).ToArray();
            _estiloCol = Enumerable.Repeat(-1, Hoja.MaxCol + 1).ToArray();
            foreach (Col c in _hoja.Cols)
                for (int i = c.De; i <= c.A; i++)
                {
                    anchos[i] = c.Oculta ? 0 : c.Ancho;
                    _estiloCol[i] = c.Estilo;
                }
            _cx = new double[Hoja.MaxCol + 1]; // _cx[c] = borde derecho de la columna c
            for (int i = 1; i <= Hoja.MaxCol; i++)
                _cx[i] = _cx[i - 1] + anchos[i];
        }

        private void Anadir(Fila f)
        {
            if (f.Alto < 0)
                f.Alto = Math.Max(_hoja.AltoDefecto, AltoPropio(f));
            if (f.Oculta)
                f.Alto = 0;
            int n = _filas.Count;
            if (n > 0 && f.N <= _filas[n - 1].N)
            {
                // Filas desordenadas o repetidas: rarísimo, pero el formato lo permite.
                int i = Indice(f.N);
                if (i >= 0) _filas[i] = f; else _filas.Insert(~i, f);
                for (int k = 0; k < _filas.Count; k++) Colocar(k);
            }
            else
            {
                _filas.Add(f);
                Colocar(n);
            }
            _ultF = Math.Max(_ultF, f.N);
            for (int i = f.Celdas.Length - 1; i >= 0; i--)
                if (f.Celdas[i].Tipo != Tipo.Vacia || _libro.Estilos[f.Celdas[i].Estilo].Fondo != null)
                {
                    _ultC = Math.Max(_ultC, f.Celdas[i].Col);
                    break;
                }
        }

        private void Colocar(int i)
        {
            Fila f = _filas[i];
            f.Arriba = i == 0 ? (f.N - 1) * _altoDef : _filas[i - 1].Arriba + _filas[i - 1].Alto + (f.N - _filas[i - 1].N - 1) * _altoDef;
        }

        /// <summary>El alto que Excel le pondría a una fila que no lo trae escrito.</summary>
        private double AltoPropio(Fila f)
        {
            double alto = 0;
            foreach (Celda c in f.Celdas)
            {
                if (c.Tipo == Tipo.Vacia) continue;
                Estilo e = _libro.Estilos[c.Estilo];
                double linea = e.Fuente.Puntos * 96 / 72 * 1.3;
                int lineas = 1;
                if (e.Ajustar && (c.Tipo == Tipo.Compartido || c.Tipo == Tipo.Suelto))
                {
                    double caben = Math.Max(1, (_cx[c.Col] - _cx[c.Col - 1] - 5) / (e.Fuente.Puntos * 96 / 72 * 0.5));
                    lineas = 0;
                    foreach (string t in _libro.Texto(c).ToString().Split('\n'))
                        lineas += Math.Max(1, (int)Math.Ceiling(t.Length / caben));
                }
                alto = Math.Max(alto, Math.Min(546, Math.Round(linea * lineas)));
            }
            return alto;
        }

        private int Indice(int n)
        {
            int a = 0, b = _filas.Count - 1;
            while (a <= b)
            {
                int m = (a + b) >> 1, k = _filas[m].N;
                if (k == n) return m;
                if (k < n) a = m + 1; else b = m - 1;
            }
            return ~a;
        }

        private Fila FilaDe(int n)
        {
            int i = Indice(n);
            return i < 0 ? null : _filas[i];
        }

        private Celda CeldaDe(int f, int c)
        {
            Fila x = FilaDe(f);
            int i = x == null ? -1 : x.Buscar(c);
            return i < 0 ? new Celda() : x.Celdas[i];
        }

        /// <summary>Borde de arriba de la fila n.</summary>
        private double YDe(int n)
        {
            int i = Indice(n);
            if (i >= 0) return _filas[i].Arriba;
            i = ~i - 1;
            return i < 0 ? (n - 1) * _altoDef : _filas[i].Arriba + _filas[i].Alto + (n - 1 - _filas[i].N) * _altoDef;
        }

        private double XDe(int c)
        {
            return _cx[Math.Max(0, Math.Min(Hoja.MaxCol, c - 1))];
        }

        private int FilaEn(double y)
        {
            int a = 0, b = _filas.Count - 1;
            while (a <= b)
            {
                int m = (a + b) >> 1;
                if (_filas[m].Arriba <= y) a = m + 1; else b = m - 1;
            }
            int n;
            if (b < 0) n = _altoDef > 0 ? 1 + (int)(y / _altoDef) : 1;
            else
            {
                Fila f = _filas[b];
                double resto = y - f.Arriba - f.Alto;
                n = resto < 0 ? f.N : _altoDef > 0 ? f.N + 1 + (int)(resto / _altoDef) : b + 1 < _filas.Count ? _filas[b + 1].N : f.N + 1;
            }
            return Math.Max(1, Math.Min(Hoja.MaxFila, n));
        }

        private int ColEn(double x)
        {
            int a = 1, b = Hoja.MaxCol;
            while (a < b)
            {
                int m = (a + b) >> 1;
                if (_cx[m] > x) b = m; else a = m + 1;
            }
            return a;
        }

        // ------------------------------------------------------------ vista

        /// <summary>De píxeles del modelo a unidades de pantalla, en píxeles enteros.</summary>
        private double P(double v)
        {
            return Math.Round(v * _z * _ppp) / _ppp;
        }

        private double Px { get { return 1 / _ppp; } }
        private double AnchoCab { get { return P(Math.Max(3, _ultF.ToString().Length) * 7.5 + 12); } }
        private double AltoCab { get { return P(20); } }

        private double FijoX
        {
            get { double v = P(_cx[Math.Min(_fijasC, Hoja.MaxCol)]); return v < (ActualWidth - AnchoCab) * 0.85 ? v : 0; }
        }

        private double FijoY
        {
            get { double v = _fijasF > 0 ? P(YDe(_fijasF + 1)) : 0; return v < (ActualHeight - AltoCab) * 0.85 ? v : 0; }
        }

        public double X { get { return _x; } }
        public double Y { get { return _y; } }
        public double Escala { get { return _z; } }
        public double VistaX { get { return Math.Max(1, ActualWidth - (_conCols ? AnchoCab : 0)); } }
        public double VistaY { get { return Math.Max(1, ActualHeight - (_conCols ? AltoCab : 0)); } }
        // Un poco más de lo usado, para que el final no quede pegado al borde.
        public double TotalX { get { return _conCols ? P(_cx[Math.Min(Hoja.MaxCol, _ultC + 2)]) : 0; } }
        public double TotalY { get { return _conCols ? P(YDe(Math.Min(Hoja.MaxFila, _ultF + 4))) : 0; } }

        public void MoverA(double x, double y)
        {
            _x = Math.Round(Math.Max(0, Math.Min(x, TotalX - VistaX)) * _ppp) / _ppp;
            _y = Math.Round(Math.Max(0, Math.Min(y, TotalY - VistaY)) * _ppp) / _ppp;
            Avisar();
        }

        private void Avisar()
        {
            InvalidateVisual();
            if (VistaCambiada != null)
                VistaCambiada();
        }

        public void Zoom(double z, Point centro)
        {
            if (!_conCols)
                return;
            z = Math.Max(0.2, Math.Min(5, z));
            if (Math.Abs(z - 1) < 0.03) z = 1;
            double mx = (_x + Math.Max(0, centro.X - AnchoCab)) / _z, my = (_y + Math.Max(0, centro.Y - AltoCab)) / _z;
            _z = z;
            Olvidar();
            MoverA(mx * z - Math.Max(0, centro.X - AnchoCab), my * z - Math.Max(0, centro.Y - AltoCab));
        }

        /// <summary>Suelta lo que se puede rehacer, al pasar a otra hoja.</summary>
        public void Dormir()
        {
            Olvidar();
        }

        private void Olvidar()
        {
            _textos.Clear();
            _cabeceras.Clear();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            MoverA(_x, _y);
        }

        protected override HitTestResult HitTestCore(PointHitTestParameters p)
        {
            return new PointHitTestResult(this, p.HitPoint);
        }

        // ------------------------------------------------------------ dibujo

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            PresentationSource ps = PresentationSource.FromVisual(this);
            double ppp = ps == null || ps.CompositionTarget == null ? 1 : ps.CompositionTarget.TransformToDevice.M11;
            if (ppp != _ppp)
            {
                _ppp = ppp;
                Olvidar();
            }
            if (!_conCols || w < 20 || h < 20)
                return;
            if (_textos.Count > MaxTextos)
                Olvidar();

            double hx = AnchoCab, hy = AltoCab, fx = FijoX, fy = FijoY;
            // Cuatro zonas: la que se mueve y las inmovilizadas.
            Zona(dc, new Rect(hx + fx, hy + fy, Math.Max(0, w - hx - fx), Math.Max(0, h - hy - fy)), hx - _x, hy - _y);
            if (fy > 0) Zona(dc, new Rect(hx + fx, hy, Math.Max(0, w - hx - fx), fy), hx - _x, hy);
            if (fx > 0) Zona(dc, new Rect(hx, hy + fy, fx, Math.Max(0, h - hy - fy)), hx, hy - _y);
            if (fx > 0 && fy > 0) Zona(dc, new Rect(hx, hy, fx, fy), hx, hy);
            if (fx > 0) dc.DrawRectangle(RayaFija, null, new Rect(hx + fx - Px, hy, Px, h - hy));
            if (fy > 0) dc.DrawRectangle(RayaFija, null, new Rect(hx, hy + fy - Px, w - hx, Px));

            Cabeceras(dc, w, h, hx, hy, fx, fy);
        }

        private void Cabeceras(DrawingContext dc, double w, double h, double hx, double hy, double fx, double fy)
        {
            dc.DrawRectangle(FondoCabecera, null, new Rect(0, 0, w, hy));
            dc.DrawRectangle(FondoCabecera, null, new Rect(0, 0, hx, h));
            int c1 = Math.Min(_c, _c2), c2 = Math.Max(_c, _c2), f1 = Math.Min(_f, _f2), f2 = Math.Max(_f, _f2);
            for (int k = 0; k < 2; k++)
            {
                double ox = k == 0 ? hx - _x : hx, desde = k == 0 ? hx + fx : hx, hasta = k == 0 ? w : hx + fx;
                if (hasta > desde)
                {
                    dc.PushClip(new RectangleGeometry(new Rect(desde, 0, hasta - desde, hy)));
                    for (int c = ColEn((desde - ox) / _z); c <= Hoja.MaxCol; c++)
                    {
                        double a = ox + P(_cx[c - 1]), b = ox + P(_cx[c]);
                        if (a >= hasta) break;
                        if (b <= a) continue;
                        bool sel = c >= c1 && c <= c2;
                        if (sel) dc.DrawRectangle(FondoCabeceraSel, null, new Rect(a, 0, b - a, hy));
                        FormattedText t = TextoCab(Rango.Letras(c), sel);
                        dc.DrawText(t, new Point(Math.Round((a + b - t.Width) / 2), Math.Round((hy - t.Height) / 2)));
                        dc.DrawRectangle(RayaCabecera, null, new Rect(b - Px, 0, Px, hy));
                    }
                    dc.Pop();
                }
                double oy = k == 0 ? hy - _y : hy;
                desde = k == 0 ? hy + fy : hy;
                hasta = k == 0 ? h : hy + fy;
                if (hasta > desde)
                {
                    dc.PushClip(new RectangleGeometry(new Rect(0, desde, hx, hasta - desde)));
                    foreach (int f in FilasVisibles((desde - oy) / _z, (hasta - oy) / _z))
                    {
                        double a = oy + P(YDe(f)), b = oy + P(YDe(f + 1));
                        bool sel = f >= f1 && f <= f2;
                        if (sel) dc.DrawRectangle(FondoCabeceraSel, null, new Rect(0, a, hx, b - a));
                        FormattedText t = TextoCab(f.ToString(), sel);
                        dc.DrawText(t, new Point(Math.Round((hx - t.Width) / 2), Math.Round((a + b - t.Height) / 2)));
                        dc.DrawRectangle(RayaCabecera, null, new Rect(0, b - Px, hx, Px));
                    }
                    dc.Pop();
                }
            }
            dc.DrawRectangle(FondoCabecera, null, new Rect(0, 0, hx, hy));
            dc.DrawRectangle(RayaCabecera, null, new Rect(hx - Px, 0, Px, h));
            dc.DrawRectangle(RayaCabecera, null, new Rect(0, hy - Px, w, Px));
        }

        private FormattedText TextoCab(string s, bool sel)
        {
            // Se repiten en cada cuadro: se guardan mientras no cambie la escala.
            string clave = (sel ? "+" : "-") + s;
            FormattedText t;
            if (!_cabeceras.TryGetValue(clave, out t))
                _cabeceras[clave] = t = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LetraCabecera, Math.Max(5, 12 * _z),
                    sel ? Verde : TintaCabecera, null, TextFormattingMode.Display, _ppp);
            return t;
        }

        private IEnumerable<int> FilasVisibles(double y0, double y1)
        {
            int f = FilaEn(Math.Max(0, y0));
            int i = Indice(f);
            if (i < 0) i = ~i;
            double y = YDe(f);
            while (y < y1 && f <= Hoja.MaxFila)
            {
                double alto = _altoDef;
                if (i < _filas.Count && _filas[i].N == f) alto = _filas[i++].Alto;
                else if (_altoDef <= 0)
                {
                    // Con las filas ocultas de origen, saltar a la siguiente que exista.
                    if (i >= _filas.Count) yield break;
                    f = _filas[i].N;
                    continue;
                }
                if (alto > 0) yield return f;
                y += alto;
                f++;
            }
        }

        private void Zona(DrawingContext dc, Rect zona, double ox, double oy)
        {
            if (zona.Width <= 0 || zona.Height <= 0)
                return;
            dc.PushClip(new RectangleGeometry(zona));

            var cols = new List<int>();
            for (int c = ColEn((zona.Left - ox) / _z); c <= Hoja.MaxCol && ox + P(_cx[c - 1]) < zona.Right; c++)
                if (_cx[c] > _cx[c - 1]) cols.Add(c);
            List<int> filas = FilasVisibles((zona.Top - oy) / _z, (zona.Bottom - oy) / _z).ToList();
            if (cols.Count > 0 && filas.Count > 0)
                Celdas(dc, zona, ox, oy, filas, cols);
            Seleccion(dc, ox, oy);
            // Los dibujos tapan la selección, como en Excel.
            foreach (Dibujo d in _completa ? _hoja.Dibujos : new List<Dibujo>())
                Dibujar(dc, d, zona, ox, oy);
            dc.Pop();
        }

        private void Celdas(DrawingContext dc, Rect zona, double ox, double oy, List<int> filas, List<int> cols)
        {
            int nf = filas.Count, nc = cols.Count;
            var xs = new double[nc + 1];
            for (int j = 0; j < nc; j++) xs[j] = ox + P(_cx[cols[j] - 1]);
            xs[nc] = ox + P(_cx[cols[nc - 1]]);
            var ys = new double[nf + 1];
            for (int i = 0; i < nf; i++) ys[i] = oy + P(YDe(filas[i]));
            ys[nf] = oy + P(YDe(filas[nf - 1] + 1));

            if (_hoja.Lineas)
            {
                for (int j = 1; j <= nc; j++) dc.DrawRectangle(Raya, null, new Rect(xs[j] - Px, ys[0], Px, ys[nf] - ys[0]));
                for (int i = 1; i <= nf; i++) dc.DrawRectangle(Raya, null, new Rect(xs[0], ys[i] - Px, xs[nc] - xs[0], Px));
            }

            var unidas = new List<Rango>();
            if (_completa)
                foreach (Rango r in _hoja.Unidas)
                    if (r.F2 >= filas[0] && r.F1 <= filas[nf - 1] && r.C2 >= cols[0] && r.C1 <= cols[nc - 1]) unidas.Add(r);

            // Fondos.
            var est = new Estilo[nf, nc];
            var ado = new Adorno[nf, nc];
            var datos = new Fila[nf];
            for (int i = 0; i < nf; i++)
            {
                datos[i] = FilaDe(filas[i]);
                for (int j = 0; j < nc; j++)
                {
                    int k = datos[i] == null ? -1 : datos[i].Buscar(cols[j]);
                    Celda c = k < 0 ? new Celda() : datos[i].Celdas[k];
                    Estilo e = est[i, j] = Ver(datos[i], filas[i], cols[j], k >= 0, c, out ado[i, j]);
                    Brush b = ado[i, j].Escala != null ? Brocha(ado[i, j].Escala.Value) : e.Fondo;
                    if (b != null)
                        dc.DrawRectangle(b, null, new Rect(new Point(xs[j] - Px, ys[i] - Px), new Point(xs[j + 1], ys[i + 1])));
                    if (ado[i, j].B > ado[i, j].A)
                    {
                        double an = xs[j + 1] - xs[j] - 4 * Px;
                        var g = new LinearGradientBrush(ado[i, j].Barra, Paleta.Mezclar(ado[i, j].Barra, Colors.White, 0.7), 0);
                        dc.DrawRectangle(g, null, new Rect(xs[j] + Px + an * ado[i, j].A, ys[i] + Px, Math.Max(Px, an * (ado[i, j].B - ado[i, j].A)), Math.Max(Px, ys[i + 1] - ys[i] - 3 * Px)));
                    }
                }
            }
            foreach (Rango r in unidas)
            {
                Celda c = CeldaDe(r.F1, r.C1);
                Adorno a;
                Fila f = FilaDe(r.F1);
                Estilo e = Ver(f, r.F1, r.C1, f != null && f.Buscar(r.C1) >= 0, c, out a);
                Rect q = RectDe(r, ox, oy);
                Brush b = a.Escala != null ? Brocha(a.Escala.Value) : e.Fondo;
                // Sin fondo se tapa solo el interior, para no comerse la cuadrícula de alrededor.
                if (q.Width > Px && q.Height > Px)
                    dc.DrawRectangle(b ?? Brushes.White, null, b == null ? new Rect(q.X, q.Y, q.Width - Px, q.Height - Px) : new Rect(q.X - Px, q.Y - Px, q.Width + Px, q.Height + Px));
            }

            // Los textos se colocan antes de pintar los bordes: el que se sale de su celda borra la cuadrícula que pisa.
            var puestas = new List<Puesta>();
            for (int i = 0; i < nf; i++)
                if (datos[i] != null)
                    TextosDeFila(dc, datos[i], ys[i], ys[i + 1], ox, cols, unidas, puestas);
            foreach (Rango r in unidas)
                TextoUnido(r, ox, oy, puestas);

            for (int i = 0; i < nf; i++)
                for (int j = 0; j < nc; j++)
                {
                    Bordes b = est[i, j].Bordes;
                    if (b == Bordes.Ninguno) continue;
                    double x0 = xs[j] - Px, x1 = xs[j + 1] - Px, y0 = ys[i] - Px, y1 = ys[i + 1] - Px;
                    Rango? u = null;
                    foreach (Rango r in unidas)
                        if (r.Tiene(filas[i], cols[j])) { u = r; break; }
                    if (u == null || u.Value.C1 == cols[j]) Linea(dc, b.Izq, x0, y0, y1, true);
                    if (u == null || u.Value.C2 == cols[j]) Linea(dc, b.Der, x1, y0, y1, true);
                    if (u == null || u.Value.F1 == filas[i]) Linea(dc, b.Arr, y0, x0, x1, false);
                    if (u == null || u.Value.F2 == filas[i]) Linea(dc, b.Aba, y1, x0, x1, false);
                    if (b.Diag.Grosor > 0 && u == null)
                    {
                        var p = new Pen(Brocha(b.Diag.Tinta), b.Diag.Grosor * Px);
                        if (b.DiagBaja) dc.DrawLine(p, new Point(x0, y0), new Point(x1, y1));
                        if (b.DiagSube) dc.DrawLine(p, new Point(x0, y1), new Point(x1, y0));
                    }
                }

            foreach (Puesta p in puestas)
            {
                if (p.Recortar) dc.PushClip(new RectangleGeometry(p.Hueco));
                dc.PushTransform(new TranslateTransform(p.P.X, p.P.Y));
                dc.DrawDrawing(p.T.D);
                dc.Pop();
                if (p.T.D2 != null)
                {
                    dc.PushTransform(new TranslateTransform(Math.Round((p.Hueco.Right - 3 * _z - p.T.W2) * _ppp) / _ppp, p.P.Y));
                    dc.DrawDrawing(p.T.D2);
                    dc.Pop();
                }
                if (p.Recortar) dc.Pop();
            }

            for (int i = 0; i < nf; i++)
                for (int j = 0; j < nc; j++)
                {
                    if (ado[i, j].Icono != null)
                    {
                        var t = new FormattedText(ado[i, j].Icono, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Symbol"),
                            13 * _z, Brocha(ado[i, j].TintaIcono), null, TextFormattingMode.Display, _ppp);
                        dc.DrawText(t, new Point(xs[j] + 3 * _z, Math.Round((ys[i] + ys[i + 1] - t.Height) / 2)));
                    }
                    Mini mini;
                    if (_completa && _hoja.Minis.Count > 0 && _hoja.Minis.TryGetValue((long)filas[i] * 32768 + cols[j], out mini))
                        Minigrafico(dc, mini, new Rect(xs[j] + 2 * _z, ys[i] + 2 * _z, Math.Max(0, xs[j + 1] - xs[j] - 4 * _z), Math.Max(0, ys[i + 1] - ys[i] - 4 * _z)));
                    if (_completa && ConFiltro(filas[i], cols[j]))
                        Flecha(dc, xs[j + 1], ys[i + 1], Math.Min(ys[i + 1] - ys[i], xs[j + 1] - xs[j]));
                }
        }

        private void Minigrafico(DrawingContext dc, Mini m, Rect r)
        {
            if (m.Valores == null || r.Width < 4 || r.Height < 4 || !m.Valores.Any(v => v != null))
                return;
            double min = m.Valores.Min().Value, max = m.Valores.Max().Value;
            int n = m.Valores.Length;
            if (m.Clase != 0) { min = Math.Min(0, min); max = Math.Max(0, max); }
            double alto = max > min ? max - min : 1;
            Func<double, double> y = v => max > min ? r.Bottom - (v - min) / alto * r.Height : r.Y + r.Height / 2;
            double paso = r.Width / n;
            if (m.Clase == 0)
            {
                var pluma = new Pen(Brocha(m.Tinta), 1.2 * _z);
                Point? antes = null;
                for (int i = 0; i < n; i++)
                {
                    double? v = m.Valores[i];
                    if (v == null) { antes = null; continue; }
                    var p = new Point(n == 1 ? r.X + r.Width / 2 : r.X + i * r.Width / (n - 1), y(v.Value));
                    if (antes != null) dc.DrawLine(pluma, antes.Value, p);
                    if (m.Marcas || (m.MarcaNegativos && v < 0))
                        dc.DrawEllipse(Brocha(v < 0 && m.MarcaNegativos ? m.Negativo : m.Tinta), null, p, 1.8 * _z, 1.8 * _z);
                    antes = p;
                }
                return;
            }
            for (int i = 0; i < n; i++)
            {
                double? v = m.Valores[i];
                if (v == null || v == 0) continue;
                double medio = r.Y + r.Height / 2;
                double a = m.Clase == 2 ? medio : y(0), b = m.Clase == 2 ? (v > 0 ? r.Y : r.Bottom) : y(v.Value);
                Color c = v < 0 && (m.MarcaNegativos || m.Clase == 2) ? m.Negativo : m.Tinta;
                dc.DrawRectangle(Brocha(c), null, new Rect(r.X + i * paso + paso * 0.1, Math.Min(a, b), Math.Max(Px, paso * 0.8), Math.Max(Px, Math.Abs(b - a))));
            }
        }

        private bool ConFiltro(int f, int c)
        {
            if (_hoja.Filtro != null && f == _hoja.Filtro.Value.F1 && c >= _hoja.Filtro.Value.C1 && c <= _hoja.Filtro.Value.C2)
                return true;
            foreach (Tabla t in _hoja.Tablas)
                if (t.Filtro && t.Cabeceras > 0 && f == t.R.F1 && c >= t.R.C1 && c <= t.R.C2) return true;
            return false;
        }

        private void Flecha(DrawingContext dc, double x, double y, double sitio)
        {
            double l = Math.Round(Math.Min(16 * _z, sitio - 2));
            if (l < 6) return;
            var r = new Rect(x - l - 2 * Px, y - l - 2 * Px, l, l);
            dc.DrawRectangle(RayaCabecera, null, r);
            r.Inflate(-Px, -Px);
            dc.DrawRectangle(Brushes.White, null, r);
            var g = new StreamGeometry();
            using (StreamGeometryContext s = g.Open())
            {
                double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, k = l / 5;
                s.BeginFigure(new Point(cx - k, cy - k / 2), true, true);
                s.LineTo(new Point(cx + k, cy - k / 2), false, false);
                s.LineTo(new Point(cx, cy + k / 2), false, false);
            }
            dc.DrawGeometry(TintaCabecera, null, g);
        }

        private void Linea(DrawingContext dc, Borde b, double en, double de, double a, bool vertical)
        {
            if (b.Grosor == 0)
                return;
            Brush t = Brocha(b.Tinta);
            double g = b.Grosor * Px, ini = b.Grosor == 1 ? en : en - Px;
            if (b.Doble)
            {
                Trozo(dc, t, ini, Px, de, a + Px, vertical);
                Trozo(dc, t, ini + 2 * Px, Px, de, a + Px, vertical);
            }
            else if (b.Trazo == 0)
                Trozo(dc, t, ini, g, de, a + (b.Grosor == 1 ? Px : g - Px), vertical);
            else
            {
                double raya = (b.Trazo == 1 ? 4 : 1) * Px, paso = (b.Trazo == 1 ? 6 : 2) * Px;
                var p = new Pen(t, g) { DashStyle = new DashStyle(new[] { raya / g, (paso - raya) / g }, 0), DashCap = PenLineCap.Flat };
                double m = ini + g / 2;
                dc.DrawLine(p, vertical ? new Point(m, de) : new Point(de, m), vertical ? new Point(m, a) : new Point(a, m));
            }
        }

        private static void Trozo(DrawingContext dc, Brush t, double en, double g, double de, double a, bool vertical)
        {
            dc.DrawRectangle(t, null, vertical ? new Rect(en, de, g, Math.Max(0, a - de)) : new Rect(de, en, Math.Max(0, a - de), g));
        }

        private Rect RectDe(Rango r, double ox, double oy)
        {
            double x0 = ox + P(_cx[r.C1 - 1]), x1 = ox + P(_cx[r.C2]), y0 = oy + P(YDe(r.F1)), y1 = oy + P(YDe(r.F2 + 1));
            return new Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }

        private Estilo Ver(Fila fila, int f, int c, bool hay, Celda celda, out Adorno a)
        {
            a = new Adorno();
            Estilo e = _libro.Estilos[hay ? celda.Estilo : fila != null && fila.Estilo >= 0 ? fila.Estilo : Math.Max(0, _estiloCol[c])];
            if (!_completa)
                return e;
            foreach (Tabla t in _hoja.Tablas)
            {
                if (!t.R.Tiene(f, c)) continue;
                int i = f - t.R.F1 - t.Cabeceras, j = c - t.R.C1;
                if (i < 0) { if (t.Cabecera != null) e = e.Con(t.Cabecera, false); }
                else if (f > t.R.F2 - t.Totales) { if (t.Total != null) e = e.Con(t.Total, false); }
                else
                {
                    if (t.PrimeraCol && c == t.R.C1 && t.Primera != null) e = e.Con(t.Primera, false);
                    if (t.UltimaCol && c == t.R.C2 && t.Ultima != null) e = e.Con(t.Ultima, false);
                    Retoque banda = t.Bandas ? (i % 2 == 0 ? t.Banda1 : t.Banda2) : t.BandasCol ? (j % 2 == 0 ? t.Banda1 : t.Banda2) : null;
                    if (banda != null) e = e.Con(banda, false);
                }
                if (t.Todo != null) e = e.Con(t.Todo, false);
                break;
            }
            List<Retoque> cumplidos = null;
            foreach (Regla r in _hoja.Reglas)
                if (r.Aplicar(f, c, celda, CeldaDe, ref a))
                {
                    if (r.Retoque != null) (cumplidos ?? (cumplidos = new List<Retoque>())).Add(r.Retoque);
                    if (r.Parar) break;
                }
            // Se suman todas; donde chocan manda la de más prioridad, que se pone la última.
            if (cumplidos != null)
                for (int i = cumplidos.Count - 1; i >= 0; i--)
                    e = e.Con(cumplidos[i], true);
            return e;
        }

        // ------------------------------------------------------------ textos

        private bool Libre(Fila f, int col, List<Rango> unidas)
        {
            int k = f.Buscar(col);
            if (k >= 0 && f.Celdas[k].Tipo != Tipo.Vacia) return false;
            foreach (Rango r in unidas)
                if (r.Tiene(f.N, col)) return false;
            return true;
        }

        private void TextosDeFila(DrawingContext dc, Fila f, double y0, double y1, double ox, List<int> cols, List<Rango> unidas, List<Puesta> salida)
        {
            if (y1 - y0 < 3)
                return;
            // Las celdas visibles y, por si se desbordan hacia aquí, la anterior y la siguiente con algo.
            int a = f.Buscar(cols[0]), b = f.Buscar(cols[cols.Count - 1]);
            if (a < 0) a = ~a;
            if (b < 0) b = ~b - 1;
            int antes = a - 1, despues = b + 1;
            while (antes > 0 && f.Celdas[antes].Tipo == Tipo.Vacia) antes--;
            while (despues < f.Celdas.Length && f.Celdas[despues].Tipo == Tipo.Vacia) despues++;
            for (int i = Math.Max(0, antes); i <= Math.Min(f.Celdas.Length - 1, despues); i++)
            {
                Celda c = f.Celdas[i];
                if (c.Tipo == Tipo.Vacia || _cx[c.Col] <= _cx[c.Col - 1]) continue;
                bool unida = false;
                foreach (Rango r in unidas)
                    if (r.Tiene(f.N, c.Col)) { unida = true; break; }
                if (unida) continue;

                int hasta = c.Col;
                Estilo base0 = _libro.Estilos[c.Estilo];
                if (base0.Horizontal == Lado.CentroSeleccion)
                    while (hasta < Hoja.MaxCol)
                    {
                        int k = f.Buscar(hasta + 1);
                        if (k < 0 || f.Celdas[k].Tipo != Tipo.Vacia || _libro.Estilos[f.Celdas[k].Estilo].Horizontal != Lado.CentroSeleccion) break;
                        hasta++;
                    }
                double x0 = ox + P(_cx[c.Col - 1]), x1 = ox + P(_cx[hasta]);
                TextoCelda t = TextoDe(f, i, x1 - x0, y1 - y0);
                if (t == null) continue;
                var hueco = new Rect(x0, y0, x1 - x0, y1 - y0);
                double sobra = t.W + 4 * _z - hueco.Width;
                if (t.Desborda && sobra > 0)
                {
                    double izq = t.Lado == Lado.Derecha ? sobra : t.Lado == Lado.Centro ? sobra / 2 : 0, der = sobra - izq;
                    int ci = c.Col, cd = hasta;
                    while (izq > 0 && ci > 1 && Libre(f, ci - 1, unidas)) { ci--; izq -= P(_cx[ci]) - P(_cx[ci - 1]); }
                    while (der > 0 && cd < Hoja.MaxCol && Libre(f, cd + 1, unidas)) { cd++; der -= P(_cx[cd]) - P(_cx[cd - 1]); }
                    double nx0 = ox + P(_cx[ci - 1]), nx1 = ox + P(_cx[cd]);
                    Point p = Colocar(t, hueco, _libro.Estilos[c.Estilo]);
                    for (int k = ci; k < cd && _hoja.Lineas; k++)
                    {
                        // La raya entre las celdas que pisa el texto desaparece, como en Excel.
                        double x = ox + P(_cx[k]);
                        if (x > p.X + t.W + Px || x < p.X) continue;
                        Adorno nada;
                        int q = f.Buscar(k);
                        Estilo e = Ver(f, f.N, k, q >= 0, q < 0 ? new Celda() : f.Celdas[q], out nada);
                        dc.DrawRectangle(e.Fondo ?? Brushes.White, null, new Rect(x - Px, y0, Px, Math.Max(0, y1 - y0 - Px)));
                    }
                    salida.Add(new Puesta { T = t, P = p, Hueco = new Rect(nx0, y0, Math.Max(0, nx1 - nx0), y1 - y0), Recortar = true });
                }
                else
                    salida.Add(new Puesta { T = t, P = Colocar(t, hueco, _libro.Estilos[c.Estilo]), Hueco = hueco, Recortar = sobra > 0 || t.H > hueco.Height + 2 });
            }
        }

        private void TextoUnido(Rango r, double ox, double oy, List<Puesta> salida)
        {
            Fila f = FilaDe(r.F1);
            int i = f == null ? -1 : f.Buscar(r.C1);
            if (i < 0 || f.Celdas[i].Tipo == Tipo.Vacia) return;
            Rect q = RectDe(r, ox, oy);
            if (q.Width < 2 || q.Height < 3) return;
            TextoCelda t = TextoDe(f, i, q.Width, q.Height);
            if (t != null)
                salida.Add(new Puesta { T = t, P = Colocar(t, q, _libro.Estilos[f.Celdas[i].Estilo]), Hueco = q, Recortar = true });
        }

        private Point Colocar(TextoCelda t, Rect r, Estilo e)
        {
            double sangria = e.Sangria * 9 * _z;
            double x = t.Lado == Lado.Derecha ? r.Right - 3 * _z - t.W - sangria : t.Lado == Lado.Centro ? r.X + (r.Width - t.W) / 2 : r.X + 2 * _z + sangria;
            double y = e.Vertical == 0 ? r.Y + _z : e.Vertical == 1 ? r.Y + (r.Height - Px - t.H) / 2 : r.Bottom - 2 * Px - t.H;
            return new Point(Math.Round(x * _ppp) / _ppp, Math.Round(y * _ppp) / _ppp);
        }

        private TextoCelda TextoDe(Fila f, int i, double ancho, double alto)
        {
            long clave = ((long)f.N << 15) | f.Celdas[i].Col;
            TextoCelda t;
            if (!_textos.TryGetValue(clave, out t))
                _textos[clave] = t = Componer(f, i, ancho, alto);
            return t;
        }

        private TextoCelda Componer(Fila f, int i, double ancho, double alto)
        {
            Celda c = f.Celdas[i];
            Adorno ad;
            Estilo e = Ver(f, f.N, c.Col, true, c, out ad);
            if (ad.OcultarValor)
                return null;
            bool numero = c.Tipo == Tipo.Numero && !_hoja.VerFormulas;
            if (numero && c.Valor == 0 && !_hoja.Ceros)
                return null;
            object origen;
            Escrito s = Escribir(f, i, e, out origen);
            if (string.IsNullOrEmpty(s.Texto) && !s.Imposible)
                return null;
            var lado = e.Horizontal == Lado.General
                ? (numero ? Lado.Derecha : c.Tipo == Tipo.Logico || c.Tipo == Tipo.Error ? Lado.Centro : Lado.Izquierda)
                : e.Horizontal == Lado.CentroSeleccion || e.Horizontal == Lado.Distribuido ? Lado.Centro
                : e.Horizontal == Lado.Relleno ? Lado.Izquierda : e.Horizontal;
            Color tinta = s.Tinta ?? e.Fuente.Tinta ?? Colors.Black;
            double dentro = Math.Max(1, ancho - 5 * _z - e.Sangria * 9 * _z);

            if (numero)
            {
                if (s.Relleno >= 0 && !s.Imposible)
                {
                    // Contabilidad: el símbolo a un lado y la cifra al otro.
                    FormattedText a = Letras(s.Texto.Substring(0, s.Relleno), e, tinta, 1), b = Letras(s.Texto.Substring(s.Relleno), e, tinta, 1);
                    if (a.WidthIncludingTrailingWhitespace + b.Width <= ancho)
                    {
                        var r = new TextoCelda { D = Grabar(a), D2 = Grabar(b), W = 0, W2 = b.WidthIncludingTrailingWhitespace, H = Math.Max(a.Height, b.Height), Lado = Lado.Izquierda };
                        return r;
                    }
                    s.Imposible = true;
                }
                FormattedText t = s.Imposible ? null : Letras(s.Texto, e, tinta, 1);
                if (t != null && t.Width > ancho && e.Giro == 0 && !e.Encoger)
                {
                    if (e.Formato.EsGeneral)
                        for (int n = 10; n >= 1 && t != null && t.Width > ancho; n--)
                        {
                            string corto = Formato.General(c.Valor, n);
                            t = Math.Abs(c.Valor) >= 1 && corto == "0" ? null : Letras(corto, e, tinta, 1);
                        }
                    if (t != null && t.Width > ancho) t = null;
                }
                if (t == null)
                {
                    double una = Math.Max(1, Letras("#", e, tinta, 1).Width);
                    t = Letras(new string('#', Math.Max(1, Math.Min(400, (int)(dentro / una)))), e, tinta, 1);
                }
                return Girar(Reducir(t, s.Texto, e, tinta, dentro), e, lado, false);
            }

            string texto = s.Texto;
            bool ajustar = e.Ajustar && e.Giro == 0;
            if (e.Giro == 255)
                texto = string.Join("\n", texto.Select(x => x.ToString()));
            else if (!ajustar)
                texto = texto.Replace("\n", "");
            if (e.Horizontal == Lado.Relleno && texto.Length > 0)
            {
                double una = Math.Max(1, Letras(texto, e, tinta, 1).WidthIncludingTrailingWhitespace);
                texto = string.Concat(Enumerable.Repeat(texto, Math.Max(1, Math.Min(500, (int)(dentro / una)))));
            }
            int max = ajustar ? 8000 : 1000;
            if (texto.Length > max) texto = texto.Substring(0, max);
            FormattedText ft = Letras(texto, e, tinta, 1);
            var rico = origen as Rico;
            if (rico != null && texto == rico.Texto)
                foreach (Rico.Trozo q in rico.Trozos)
                    if (q.Largo > 0) Vestir(ft, q.Fuente, q.Ini, q.Largo);
            if (ajustar)
            {
                ft.MaxTextWidth = dentro + 2 * _z;
                ft.TextAlignment = lado == Lado.Derecha ? TextAlignment.Right : lado == Lado.Centro ? TextAlignment.Center : TextAlignment.Left;
                return new TextoCelda { D = Grabar(ft), W = ft.MaxTextWidth, H = ft.Height, Lado = lado };
            }
            if (e.Encoger) ft = Reducir(ft, texto, e, tinta, dentro);
            if (c.Tipo == Tipo.Logico || c.Tipo == Tipo.Error)
            {
                // No se salen de su celda: si no caben, se encogen lo justo para poder leerlos.
                if (e.Giro == 0 && ft.Width > dentro) ft = Letras(texto, e, tinta, Math.Max(0.1, dentro / ft.Width * 0.98));
                return Girar(ft, e, lado, false);
            }
            return Girar(ft, e, lado, e.Horizontal != Lado.Relleno && e.Giro == 0);
        }

        private FormattedText Reducir(FormattedText t, string texto, Estilo e, Color tinta, double dentro)
        {
            return e.Encoger && t.Width > dentro ? Letras(texto, e, tinta, Math.Max(0.1, dentro / t.Width * 0.98)) : t;
        }

        private FormattedText Letras(string s, Estilo e, Color tinta, double k)
        {
            var t = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, e.Fuente.Tipo, e.Fuente.Em(_z) * k,
                Brocha(tinta), null, TextFormattingMode.Display, _ppp);
            Rayar(t, e.Fuente, 0, s.Length);
            return t;
        }

        private void Vestir(FormattedText t, Fuente f, int ini, int n)
        {
            t.SetFontTypeface(f.Tipo, ini, n);
            t.SetFontSize(f.Em(_z), ini, n);
            t.SetForegroundBrush(Brocha(f.Tinta ?? Colors.Black), ini, n);
            Rayar(t, f, ini, n);
        }

        private static void Rayar(FormattedText t, Fuente f, int ini, int n)
        {
            if (n == 0 || (f.Subrayado == 0 && !f.Tachada))
                return;
            var d = new TextDecorationCollection();
            if (f.Subrayado > 0) d.Add(TextDecorations.Underline);
            if (f.Tachada) d.Add(TextDecorations.Strikethrough);
            t.SetTextDecorations(d, ini, n);
        }

        private static Drawing Grabar(FormattedText t)
        {
            var g = new DrawingGroup();
            using (DrawingContext d = g.Open()) d.DrawText(t, new Point());
            g.Freeze();
            return g;
        }

        private static TextoCelda Girar(FormattedText t, Estilo e, Lado lado, bool desborda)
        {
            double w = t.WidthIncludingTrailingWhitespace, h = t.Height;
            if (e.Giro == 0 || e.Giro == 255)
                return new TextoCelda { D = Grabar(t), W = w, H = h, Lado = lado, Desborda = desborda };
            double grados = e.Giro <= 90 ? -e.Giro : e.Giro - 90;
            var giro = new RotateTransform(grados);
            Rect caja = giro.TransformBounds(new Rect(0, 0, w, h));
            var g = new DrawingGroup();
            using (DrawingContext d = g.Open())
            {
                d.PushTransform(new TranslateTransform(-caja.X, -caja.Y));
                d.PushTransform(giro);
                d.DrawText(t, new Point());
                d.Pop();
                d.Pop();
            }
            g.Freeze();
            return new TextoCelda { D = g, W = caja.Width, H = caja.Height, Lado = lado };
        }

        private Escrito Escribir(Fila f, int i, Estilo e, out object origen)
        {
            Celda c = f.Celdas[i];
            origen = null;
            if (_hoja.VerFormulas && f.Formulas != null && f.Formulas[i] != null)
                return new Escrito(Formula(f, i));
            switch (c.Tipo)
            {
                case Tipo.Numero: return e.Formato.Numero(c.Valor, _libro.Desde1904);
                case Tipo.Logico: return new Escrito(c.Valor != 0 ? Textos.Verdadero : Textos.Falso);
                case Tipo.Error: return new Escrito(Funciones.Error(_libro.Texto(c).ToString()));
                case Tipo.Vacia: return new Escrito("");
                default:
                    origen = _libro.Texto(c);
                    return e.Formato.Texto(origen.ToString());
            }
        }

        // ------------------------------------------------------------ imágenes y formas

        /// <summary>En píxeles del modelo.</summary>
        private Rect SitioDe(Dibujo d)
        {
            double x0 = _cx[Math.Min(Hoja.MaxCol, d.C1)] + d.DC1, y0 = YDe(d.F1 + 1) + d.DF1;
            double x1 = d.C2 >= 0 ? _cx[Math.Min(Hoja.MaxCol, d.C2)] + d.DC2 : x0 + d.Ancho, y1 = d.C2 >= 0 ? YDe(d.F2 + 1) + d.DF2 : y0 + d.Alto;
            double w = Math.Max(0, x1 - x0), h = Math.Max(0, y1 - y0);
            return new Rect(x0 + w * d.GX, y0 + h * d.GY, Math.Max(0, w * d.GAncho), Math.Max(0, h * d.GAlto));
        }

        private void Dibujar(DrawingContext dc, Dibujo d, Rect zona, double ox, double oy)
        {
            Rect m = SitioDe(d);
            var r = new Rect(ox + P(m.X), oy + P(m.Y), P(m.Width), P(m.Height));
            if (d.Figura == 3)
            {
                if (!r.IntersectsWith(zona) && !zona.Contains(r.TopLeft)) return;
                dc.DrawLine(new Pen(Brocha(d.Linea ?? Colors.Black), Math.Max(Px, _z)),
                    new Point(d.VolteadoH ? r.Right : r.X, d.VolteadoV ? r.Bottom : r.Y), new Point(d.VolteadoH ? r.X : r.Right, d.VolteadoV ? r.Y : r.Bottom));
                return;
            }
            if (r.Width < 1 || r.Height < 1 || !r.IntersectsWith(zona))
                return;
            if (d.Imagen != null)
            {
                dc.DrawImage(d.Imagen, r);
                return;
            }
            if (d.Grafico != null)
            {
                // Dibujado al 100 % y escalado: es vectorial.
                dc.PushTransform(new TranslateTransform(r.X, r.Y));
                dc.PushTransform(new ScaleTransform(_z, _z));
                dc.DrawDrawing(d.Grafico.Hecho(m.Width, m.Height));
                dc.Pop();
                dc.Pop();
                return;
            }
            bool hueco = d.EsGrafico || (d.Fondo == null && d.Linea == null);
            Brush relleno = hueco ? Liso(0xFA, 0xFA, 0xFA) : d.Fondo;
            Pen contorno = hueco ? new Pen(RayaCabecera, Px) : d.Linea == null ? null : new Pen(Brocha(d.Linea.Value), _z);
            if (d.Figura == 1) dc.DrawEllipse(relleno, contorno, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width / 2, r.Height / 2);
            else if (d.Figura == 2) dc.DrawRoundedRectangle(relleno, contorno, r, Math.Min(r.Width, r.Height) / 6, Math.Min(r.Width, r.Height) / 6);
            else dc.DrawRectangle(relleno, contorno, r);
            if (string.IsNullOrEmpty(d.Texto) || r.Width < 12 * _z)
                return;
            if (d.Figura == 1) r.Inflate(-r.Width * 0.146, -r.Height * 0.146); // el texto va en el rectángulo inscrito
            var t = new FormattedText(d.Texto, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LetraCabecera, Math.Max(5, 14 * _z),
                d.Tinta != null ? Brocha(d.Tinta.Value) : TintaCabecera, null, TextFormattingMode.Display, _ppp)
            {
                MaxTextWidth = Math.Max(1, r.Width - 10 * _z), MaxTextHeight = Math.Max(1, r.Height),
                TextAlignment = hueco || d.Centrado ? TextAlignment.Center : TextAlignment.Left, Trimming = TextTrimming.CharacterEllipsis
            };
            dc.DrawText(t, new Point(Math.Round(r.X + 5 * _z), Math.Round(hueco || d.Vertical == 1 ? r.Y + (r.Height - t.Height) / 2 : d.Vertical == 2 ? r.Bottom - t.Height - 4 * _z : r.Y + 4 * _z)));
        }

        // ------------------------------------------------------------ selección

        private Rango Sel
        {
            get
            {
                var r = new Rango { F1 = Math.Min(_f, _f2), F2 = Math.Max(_f, _f2), C1 = Math.Min(_c, _c2), C2 = Math.Max(_c, _c2) };
                if (_completa)
                    foreach (Rango u in _hoja.Unidas)
                        if (u.F1 <= r.F2 && u.F2 >= r.F1 && u.C1 <= r.C2 && u.C2 >= r.C1)
                            r = new Rango { F1 = Math.Min(r.F1, u.F1), F2 = Math.Max(r.F2, u.F2), C1 = Math.Min(r.C1, u.C1), C2 = Math.Max(r.C2, u.C2) };
                return r;
            }
        }

        private void Seleccion(DrawingContext dc, double ox, double oy)
        {
            Rect r = RectDe(Sel, ox, oy);
            if (r.Width < Px || r.Height < Px)
                return;
            if (_f != _f2 || _c != _c2)
                dc.DrawRectangle(Velo, null, r);
            var p = new Pen(Verde, 2 * Px);
            dc.DrawRectangle(null, p, new Rect(r.X - Px, r.Y - Px, r.Width + Px, r.Height + Px));
        }

        /// <summary>El nombre de lo seleccionado: «B4» o «B4:D9».</summary>
        public string Nombre
        {
            get
            {
                string a = Rango.Letras(_c) + _f;
                return _f == _f2 && _c == _c2 ? a : a + ":" + Rango.Letras(_c2) + _f2;
            }
        }

        /// <summary>Lo que hay de verdad en la celda activa: su fórmula o su valor completo.</summary>
        public string Contenido
        {
            get
            {
                Fila f = FilaDe(_f);
                int i = f == null ? -1 : f.Buscar(_c);
                if (i < 0) return "";
                if (f.Formulas != null && f.Formulas[i] != null) return Formula(f, i);
                Celda c = f.Celdas[i];
                Estilo e = _libro.Estilos[c.Estilo];
                switch (c.Tipo)
                {
                    case Tipo.Vacia: return "";
                    case Tipo.Numero:
                        DateTime d;
                        if (e.Formato.EsFecha && Formato.AFecha(c.Valor, _libro.Desde1904, out d))
                            return c.Valor < 1 ? d.ToString("T") : c.Valor == Math.Floor(c.Valor) ? d.ToString("d") : d.ToString("G");
                        return e.Formato.EsPorcentaje ? ((decimal)c.Valor * 100).ToString("0.##########") + "%" : c.Valor.ToString("G15");
                    case Tipo.Logico: return c.Valor != 0 ? Textos.Verdadero : Textos.Falso;
                    case Tipo.Error: return Funciones.Error(_libro.Texto(c).ToString());
                    default: return _libro.Texto(c).ToString();
                }
            }
        }

        private static string Formula(Fila f, int i)
        {
            object o = f.Formulas[i];
            var c = o as FormulaCompartida;
            string s = c == null ? (string)o : Funciones.Mover(c.Texto, f.N - c.Fila, f.Celdas[i].Col - c.Col);
            return "=" + Funciones.Traducir(s);
        }

        private void Elegir(int f, int c, bool extender)
        {
            f = Math.Max(1, Math.Min(Hoja.MaxFila, f));
            c = Math.Max(1, Math.Min(Hoja.MaxCol, c));
            if (!extender && _completa)
                foreach (Rango u in _hoja.Unidas)
                    if (u.Tiene(f, c)) { f = u.F1; c = u.C1; break; }
            _f2 = f;
            _c2 = c;
            if (!extender) { _f = f; _c = c; }
            InvalidateVisual();
            if (SeleccionCambiada != null)
                SeleccionCambiada();
        }

        private void Mostrar(int f, int c)
        {
            double x0 = P(_cx[c - 1]), x1 = P(_cx[c]), y0 = P(YDe(f)), y1 = P(YDe(f + 1)), x = _x, y = _y;
            if (c > _fijasC)
            {
                if (x0 - FijoX < x) x = x0 - FijoX;
                else if (x1 - VistaX > x) x = x1 - VistaX;
            }
            if (f > _fijasF)
            {
                if (y0 - FijoY < y) y = y0 - FijoY;
                else if (y1 - VistaY > y) y = y1 - VistaY;
            }
            if (x != _x || y != _y) MoverA(x, y);
        }

        private int FilaBajo(double y)
        {
            y -= AltoCab;
            return FilaEn(Math.Max(0, y < FijoY ? y : y + _y) / _z);
        }

        private int ColBajo(double x)
        {
            x -= AnchoCab;
            return ColEn(Math.Max(0, x < FijoX ? x : x + _x) / _z);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (!_conCols) return;
            Pulsar(e.GetPosition(this), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            _arrastra = CaptureMouse();
        }

        private void Pulsar(Point p, bool extender)
        {
            bool cabF = p.X < AnchoCab, cabC = p.Y < AltoCab;
            if (cabF && cabC) { SeleccionarTodo(); return; }
            int f = cabC ? 1 : FilaBajo(p.Y), c = cabF ? 1 : ColBajo(p.X);
            Elegir(f, c, extender);
            if (cabC) { _f = 1; _f2 = Hoja.MaxFila; }
            if (cabF) { _c = 1; _c2 = Hoja.MaxCol; }
            if (cabC || cabF) Elegir(_f2, _c2, true);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_arrastra) return;
            Point p = e.GetPosition(this);
            int f = _f2 == Hoja.MaxFila ? _f2 : FilaBajo(p.Y), c = _c2 == Hoja.MaxCol ? _c2 : ColBajo(p.X);
            if (f == _f2 && c == _c2) return;
            Elegir(f, c, true);
            if (p.X > ActualWidth || p.Y > ActualHeight || p.X < AnchoCab || p.Y < AltoCab)
                Mostrar(Math.Min(f, _ultF + 3), Math.Min(c, _ultC + 2));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            _arrastra = false;
            ReleaseMouseCapture();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            e.Handled = true;
            double pasos = e.Delta / 120.0;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                Zoom(_z * Math.Pow(1.12, pasos), e.GetPosition(this));
            else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                MoverA(_x - pasos * 90, _y);
            else
                MoverA(_x, _y - pasos * 3 * Math.Max(16, _altoDef * _z));
        }

        /// <summary>True si la tecla era para la hoja.</summary>
        public bool Tecla(Key k)
        {
            if (!_conCols) return false;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, mayus = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            int f = _f2, c = _c2, pagina = Math.Max(1, (int)((VistaY - FijoY) / _z / _hoja.AltoDefecto) - 1);
            switch (k)
            {
                case Key.Up: f = ctrl ? 1 : Paso(f, -1); break;
                case Key.Down: f = ctrl ? _ultF : Paso(f, 1); break;
                case Key.Left: c = ctrl ? 1 : c - 1; while (c > 1 && _cx[c] <= _cx[c - 1]) c--; break;
                case Key.Right: c = ctrl ? _ultC : c + 1; while (c < Hoja.MaxCol && _cx[c] <= _cx[c - 1]) c++; break;
                case Key.PageDown: f = Math.Min(f + pagina, Math.Max(f, _ultF)); break;
                case Key.PageUp: f -= pagina; break;
                case Key.Home: c = 1; if (ctrl) f = 1; break;
                case Key.End: c = _ultC; if (ctrl) f = _ultF; break;
                case Key.A: if (!ctrl) return false; SeleccionarTodo(); return true;
                case Key.C: if (!ctrl) return false; Copiar(); return true;
                case Key.Add:
                case Key.OemPlus: Zoom(_z * 1.12, new Point()); return true;
                case Key.Subtract:
                case Key.OemMinus: Zoom(_z / 1.12, new Point()); return true;
                case Key.D0:
                case Key.NumPad0: Zoom(1, new Point()); return true;
                default: return false;
            }
            Elegir(f, c, mayus);
            Mostrar(_f2, _c2);
            return true;
        }

        private int Paso(int f, int d)
        {
            do f += d; while (f > 1 && f < _ultF && YDe(f + 1) <= YDe(f));
            return f;
        }

        private void SeleccionarTodo()
        {
            _f = _c = 1;
            Elegir(_ultF, _ultC, true);
        }

        /// <summary>Lo seleccionado, como lo copia Excel: columnas con tabuladores y filas con saltos.</summary>
        public string Copia()
        {
            Rango r = Sel;
            r.F2 = Math.Min(r.F2, Math.Max(r.F1, _ultF));
            r.C2 = Math.Min(r.C2, Math.Max(r.C1, _ultC));
            var b = new StringBuilder();
            for (int n = r.F1; n <= r.F2; n++)
            {
                Fila f = FilaDe(n);
                if (f != null && f.Oculta) continue;
                for (int c = r.C1; c <= r.C2; c++)
                {
                    if (c > r.C1) b.Append('\t');
                    int i = f == null ? -1 : f.Buscar(c);
                    if (i < 0) continue;
                    object nada;
                    string t = (Escribir(f, i, _libro.Estilos[f.Celdas[i].Estilo], out nada).Texto ?? "").Replace('\u2007', ' ').Trim('\u00A0');
                    b.Append(t.IndexOfAny(new[] { '\n', '\t' }) >= 0 ? "\"" + t.Replace("\"", "\"\"") + "\"" : t);
                }
                if (n < r.F2) b.Append("\r\n");
            }
            return b.ToString();
        }

        private void Copiar()
        {
            try { Clipboard.SetDataObject(Copia(), true); }
            catch (System.Runtime.InteropServices.ExternalException) { } // otro programa tiene el portapapeles
        }
    }

    /// <summary>Las fórmulas se guardan en inglés; aquí se enseñan como las escribiría Excel en español.</summary>
    internal static class Funciones
    {
        private static readonly bool Es = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";

        private static readonly Dictionary<string, string> Nombres = (
            "SUM=SUMA;AVERAGE=PROMEDIO;COUNT=CONTAR;COUNTA=CONTARA;COUNTIF=CONTAR.SI;COUNTIFS=CONTAR.SI.CONJUNTO;SUMIF=SUMAR.SI;SUMIFS=SUMAR.SI.CONJUNTO;" +
            "AVERAGEIF=PROMEDIO.SI;AVERAGEIFS=PROMEDIO.SI.CONJUNTO;COUNTBLANK=CONTAR.BLANCO;IF=SI;IFERROR=SI.ERROR;IFNA=SI.ND;IFS=SI.CONJUNTO;AND=Y;OR=O;NOT=NO;" +
            "VLOOKUP=BUSCARV;HLOOKUP=BUSCARH;XLOOKUP=BUSCARX;LOOKUP=BUSCAR;INDEX=INDICE;MATCH=COINCIDIR;OFFSET=DESREF;INDIRECT=INDIRECTO;CHOOSE=ELEGIR;" +
            "ROUND=REDONDEAR;ROUNDUP=REDONDEAR.MAS;ROUNDDOWN=REDONDEAR.MENOS;INT=ENTERO;TRUNC=TRUNCAR;MOD=RESIDUO;SQRT=RAIZ;POWER=POTENCIA;PRODUCT=PRODUCTO;" +
            "SUMPRODUCT=SUMAPRODUCTO;SUBTOTAL=SUBTOTALES;TODAY=HOY;NOW=AHORA;DATE=FECHA;DAY=DIA;MONTH=MES;YEAR=AÑO;WEEKDAY=DIASEM;EOMONTH=FIN.MES;EDATE=FECHA.MES;" +
            "DATEDIF=SIFECHA;NETWORKDAYS=DIAS.LAB;WORKDAY=DIA.LAB;LEFT=IZQUIERDA;RIGHT=DERECHA;MID=EXTRAE;LEN=LARGO;TRIM=ESPACIOS;UPPER=MAYUSC;LOWER=MINUSC;" +
            "PROPER=NOMPROPIO;TEXT=TEXTO;VALUE=VALOR;FIND=ENCONTRAR;SEARCH=HALLAR;SUBSTITUTE=SUSTITUIR;REPLACE=REEMPLAZAR;CONCATENATE=CONCATENAR;CONCAT=CONCAT;" +
            "TEXTJOIN=UNIRCADENAS;ROW=FILA;ROWS=FILAS;COLUMN=COLUMNA;COLUMNS=COLUMNAS;TRANSPOSE=TRANSPONER;ISBLANK=ESBLANCO;ISERROR=ESERROR;ISNUMBER=ESNUMERO;" +
            "ISTEXT=ESTEXTO;ISNA=ESNOD;LARGE=K.ESIMO.MAYOR;SMALL=K.ESIMO.MENOR;MEDIAN=MEDIANA;UNIQUE=UNICOS;FILTER=FILTRAR;SORT=ORDENAR;SEQUENCE=SECUENCIA;" +
            "PMT=PAGO;PV=VA;FV=VF;NPV=VNA;IRR=TIR;RAND=ALEATORIO;RANDBETWEEN=ALEATORIO.ENTRE;HYPERLINK=HIPERVINCULO;TRUE=VERDADERO;FALSE=FALSO;SIN=SENO")
            .Split(';').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);

        private static readonly Dictionary<string, string> Errores = new Dictionary<string, string>
        {
            { "#DIV/0!", "#¡DIV/0!" }, { "#VALUE!", "#¡VALOR!" }, { "#REF!", "#¡REF!" }, { "#NAME?", "#¿NOMBRE?" }, { "#NUM!", "#¡NUM!" }, { "#NULL!", "#¡NULO!" },
            { "#SPILL!", "#¡DESBORDAMIENTO!" }, { "#CALC!", "#¡CALC!" }
        };

        public static string Error(string e)
        {
            string s;
            return Es && Errores.TryGetValue(e, out s) ? s : e;
        }

        /// <summary>Aplica «cambio» a lo que no está entre comillas (textos y nombres de hoja).</summary>
        private static string FueraDeComillas(string f, Func<string, string> cambio)
        {
            return Regex.Replace(f, "\"[^\"]*\"|'[^']*'|[^\"']+", m => m.Value[0] == '"' || m.Value[0] == '\'' ? m.Value : cambio(m.Value));
        }

        public static string Traducir(string f)
        {
            f = f.Replace("_xlfn.", "").Replace("_xlws.", "").Replace("_xlpm.", "");
            if (!Es)
                return f;
            bool coma = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == ",";
            return FueraDeComillas(f, s =>
            {
                if (coma)
                {
                    s = Regex.Replace(s, @"(?<![\w.])(\d*)\.(\d+)", "$1\u0001$2"); // decimales
                    s = s.Replace(',', ';').Replace('\u0001', ',');
                }
                return Regex.Replace(s, @"(?<![\w.!])([A-Z][A-Z0-9.]*)(?=\()|(?<![\w.!])(TRUE|FALSE)(?![\w.(])", m =>
                {
                    string n;
                    return Nombres.TryGetValue(m.Value, out n) ? n : m.Value;
                });
            });
        }

        /// <summary>Desplaza las referencias relativas, como al copiar la fórmula a otra celda.</summary>
        public static string Mover(string f, int filas, int cols)
        {
            return FueraDeComillas(f, s => Regex.Replace(s, @"(?<![\w.$])(\$?)([A-Z]{1,3})(\$?)(\d{1,7})(?![\w(.])", m =>
            {
                int fila, col;
                Rango.Ref(m.Groups[2].Value + m.Groups[4].Value, out fila, out col);
                if (m.Groups[1].Length == 0) col += cols;
                if (m.Groups[3].Length == 0) fila += filas;
                return m.Groups[1].Value + Rango.Letras(Math.Max(1, col)) + m.Groups[3].Value + Math.Max(1, fila);
            }));
        }
    }
}
