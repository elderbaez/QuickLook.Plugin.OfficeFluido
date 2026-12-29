using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>Los datos de una referencia: el texto y el número de cada celda.</summary>
    internal sealed class Datos
    {
        public string[] Textos = new string[0];
        public double?[] Numeros = new double?[0];
        public string Formato = "General";
    }

    /// <summary>Un gráfico de Excel, dibujado en píxeles al 100 % con lo que dejó guardado.</summary>
    internal sealed class Grafico
    {
        private enum Clase { Barra, Linea, Area, Circular, Dispersion, Radar }

        private sealed class Serie
        {
            public int Indice, Orden;
            public string Nombre;
            public Datos Cat, Val, X, Tam;
            public Color Tinta;
            public Color?[] Puntos;
            public bool SinRelleno, SinLinea, Marcas, Suave;
            public double Grosor = 3;
            public bool Valor, Porcentaje, Categoria, NombreSerie;
            public string FormatoRotulo;
        }

        private sealed class Grupo
        {
            public Clase Clase;
            public bool Acostado, Apilado, PorCien, VariosColores, Secundario;
            public double Hueco = 150, Solape, Agujero, Giro;
            public readonly List<Serie> Series = new List<Serie>();
        }

        private sealed class Eje
        {
            public double? Min, Max, Paso;
            public string Formato, Titulo;
            public bool Visible = true, Rayas, Inverso;
            public double LogBase;
        }

        private readonly List<Grupo> _grupos = new List<Grupo>();
        private Eje _valores = new Eje { Rayas = true }, _segundo = new Eje(), _categorias = new Eje();
        private string _titulo;
        private string _leyenda;
        private bool _sinFondo;
        private Color _fondo = Colors.White;
        private Color _tinta = Color.FromRgb(0x59, 0x59, 0x59);

        private Drawing _hecho;
        private Size _medida;

        public string Titulo { get { return _titulo; } }

        // ------------------------------------------------------------ lectura

        /// <summary>null si es de una clase que no se sabe dibujar o no tiene datos.</summary>
        public static Grafico Leer(XDocument x, Paleta paleta, Func<string, Datos> celdas)
        {
            XElement chart = x == null ? null : x.Root.Hijo("chart");
            XElement area = chart.Hijo("plotArea");
            if (area == null)
                return null;
            var g = new Grafico();
            XElement fondo = x.Root.Hijo("spPr");
            if (fondo.Hijo("noFill") != null) g._sinFondo = true;
            g._fondo = Relleno(fondo, paleta) ?? Colors.White;

            var ejes = area.Elements().Where(e => e.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal)).ToList();
            var primarios = new HashSet<string>();
            foreach (XElement e in area.Elements().Where(e => e.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal)))
            {
                string nombre = e.Name.LocalName.Replace("3D", "");
                var q = new Grupo();
                switch (nombre)
                {
                    case "barChart": q.Clase = Clase.Barra; break;
                    case "lineChart":
                    case "stockChart": q.Clase = Clase.Linea; break;
                    case "areaChart": q.Clase = Clase.Area; break;
                    case "pieChart":
                    case "ofPieChart":
                    case "doughnutChart": q.Clase = Clase.Circular; break;
                    case "scatterChart":
                    case "bubbleChart": q.Clase = Clase.Dispersion; break;
                    case "radarChart": q.Clase = Clase.Radar; break;
                    default: return null;
                }
                string como = e.Hijo("grouping").Atr("val");
                q.Acostado = e.Hijo("barDir").Atr("val") == "bar";
                q.Apilado = como == "stacked" || como == "percentStacked";
                q.PorCien = como == "percentStacked";
                q.VariosColores = e.Hijo("varyColors").Atr("val") != "0" && e.Hijo("varyColors") != null;
                q.Hueco = e.Hijo("gapWidth") == null ? 150 : e.Hijo("gapWidth").Num("val", 150);
                q.Solape = e.Hijo("overlap") == null ? 0 : e.Hijo("overlap").Num("val", 0);
                q.Agujero = nombre == "doughnutChart" ? (e.Hijo("holeSize") == null ? 0.5 : e.Hijo("holeSize").Num("val", 50) / 100) : 0;
                q.Giro = e.Hijo("firstSliceAng") == null ? 0 : e.Hijo("firstSliceAng").Num("val", 0);
                bool marcasGrupo = e.Hijo("marker") != null && e.Hijo("marker").Si("val", true);
                string estilo = e.Hijo("scatterStyle").Atr("val");
                foreach (XElement s in e.Hijos("ser"))
                    q.Series.Add(LeerSerie(s, q, paleta, celdas, e.Hijo("dLbls"), marcasGrupo, estilo, nombre));
                if (q.Series.Count == 0)
                    continue;

                // El primer eje de valores es el principal; los grupos que usen otro van al secundario.
                string[] suyos = e.Hijos("axId").Select(a => a.Atr("val")).ToArray();
                XElement valor = ejes.LastOrDefault(a => a.Name.LocalName == "valAx" && suyos.Contains(a.Hijo("axId").Atr("val")));
                if (valor != null)
                {
                    string id = valor.Hijo("axId").Atr("val");
                    if (primarios.Count == 0) primarios.Add(id);
                    q.Secundario = !primarios.Contains(id);
                    Eje eje = LeerEje(valor);
                    if (q.Secundario) g._segundo = eje; else g._valores = eje;
                }
                XElement cat = ejes.FirstOrDefault(a => a.Name.LocalName != "serAx" && suyos.Contains(a.Hijo("axId").Atr("val")) && a != valor);
                if (cat != null && !q.Secundario)
                    g._categorias = LeerEje(cat);
                g._grupos.Add(q);
            }
            if (g._grupos.Count == 0 || g._grupos.All(q => q.Series.All(s => s.Val.Numeros.All(v => v == null))))
                return null;

            XElement t = chart.Hijo("title");
            if (t != null)
                g._titulo = TextoDe(t, celdas);
            if (string.IsNullOrEmpty(g._titulo) && (chart.Hijo("autoTitleDeleted") == null || !chart.Hijo("autoTitleDeleted").Si("val", true)))
            {
                var todas = g._grupos.SelectMany(q => q.Series).ToList();
                if (todas.Count == 1 && (t != null || !string.IsNullOrEmpty(todas[0].Nombre)))
                    g._titulo = todas[0].Nombre;
            }
            XElement leyenda = chart.Hijo("legend");
            if (leyenda != null)
                g._leyenda = leyenda.Hijo("legendPos").Atr("val") ?? "r";
            return g;
        }

        private static Serie LeerSerie(XElement e, Grupo q, Paleta p, Func<string, Datos> celdas, XElement rotulosGrupo, bool marcasGrupo, string estilo, string nombre)
        {
            var s = new Serie
            {
                Indice = (int)(e.Hijo("idx") == null ? 0 : e.Hijo("idx").Num("val", 0)),
                Orden = (int)(e.Hijo("order") == null ? 0 : e.Hijo("order").Num("val", 0)),
                Nombre = TextoDe(e.Hijo("tx"), celdas),
                Cat = Referencia(e.Hijo("cat"), celdas),
                Val = Referencia(e.Hijo("val") ?? e.Hijo("yVal"), celdas),
                X = Referencia(e.Hijo("xVal"), celdas),
                Tam = Referencia(e.Hijo("bubbleSize"), celdas)
            };
            if (string.IsNullOrEmpty(s.Nombre))
                s.Nombre = (Es ? "Serie " : "Series ") + (s.Indice + 1);
            XElement sp = e.Hijo("spPr"), ln = sp.Hijo("ln");
            bool lineas = q.Clase == Clase.Linea || q.Clase == Clase.Dispersion || q.Clase == Clase.Radar;
            Color? propio = lineas ? Relleno(ln, p) : Relleno(sp, p);
            s.Tinta = propio ?? Ciclo(p, s.Indice);
            s.SinRelleno = !lineas && sp.Hijo("noFill") != null;
            s.SinLinea = lineas && ln.Hijo("noFill") != null;
            if (ln != null && ln.Attribute("w") != null) s.Grosor = Math.Max(0.5, ln.Num("w", 28575) / 9525);
            if (nombre == "stockChart" && ln == null) s.SinLinea = true;
            XElement marca = e.Hijo("marker");
            string simbolo = marca.Hijo("symbol").Atr("val");
            s.Marcas = simbolo != null ? simbolo != "none" : q.Clase == Clase.Dispersion || marcasGrupo;
            if (nombre == "bubbleChart") { s.Marcas = true; s.SinLinea = true; }
            if (q.Clase == Clase.Dispersion && estilo == "marker" && ln == null) s.SinLinea = true;
            s.Suave = e.Hijo("smooth") != null && e.Hijo("smooth").Si("val", true);
            foreach (XElement d in e.Hijos("dPt"))
            {
                int i = (int)(d.Hijo("idx") == null ? -1 : d.Hijo("idx").Num("val", -1));
                if (i < 0 || i > 10000) continue;
                if (s.Puntos == null) s.Puntos = new Color?[i + 1];
                else if (i >= s.Puntos.Length) Array.Resize(ref s.Puntos, i + 1);
                s.Puntos[i] = d.Hijo("spPr").Hijo("noFill") != null ? Colors.Transparent : Relleno(d.Hijo("spPr"), p);
            }
            XElement r = e.Hijo("dLbls") ?? rotulosGrupo;
            if (r != null && r.Hijo("delete") == null)
            {
                Func<string, bool> si = n => r.Hijo(n) != null && r.Hijo(n).Si("val", true);
                s.Valor = si("showVal");
                s.Porcentaje = si("showPercent");
                s.Categoria = si("showCatName");
                s.NombreSerie = si("showSerName");
                XElement f = r.Hijo("numFmt");
                if (f != null && f.Atr("sourceLinked") != "1") s.FormatoRotulo = f.Atr("formatCode");
            }
            return s;
        }

        private static bool Es { get { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es"; } }

        private static Color Ciclo(Paleta p, int i)
        {
            Color c = p.Tema(4 + i % 6, 0);
            int vuelta = i / 6;
            return vuelta == 0 ? c : Paleta.Matizar(c, vuelta % 2 == 1 ? -0.4 : 0.4);
        }

        private static Color? Relleno(XElement sp, Paleta p)
        {
            if (sp == null) return null;
            XElement s = sp.Hijo("solidFill");
            if (s != null) return p.Dibujo(s.Primero());
            XElement g = sp.Hijo("gradFill");
            return g == null ? null : p.Dibujo(g.Todos("gs").Select(x => x.Primero()).FirstOrDefault());
        }

        private static Eje LeerEje(XElement e)
        {
            var a = new Eje();
            XElement s = e.Hijo("scaling");
            if (s.Hijo("min") != null) a.Min = s.Hijo("min").Num("val", 0);
            if (s.Hijo("max") != null) a.Max = s.Hijo("max").Num("val", 0);
            if (s.Hijo("logBase") != null) a.LogBase = s.Hijo("logBase").Num("val", 10);
            a.Inverso = s.Hijo("orientation").Atr("val") == "maxMin";
            if (e.Hijo("majorUnit") != null) a.Paso = e.Hijo("majorUnit").Num("val", 0);
            a.Visible = e.Hijo("delete") == null || !e.Hijo("delete").Si("val", true);
            a.Rayas = e.Hijo("majorGridlines") != null;
            XElement f = e.Hijo("numFmt");
            if (f != null && f.Atr("sourceLinked") != "1") a.Formato = f.Atr("formatCode");
            if (e.Hijo("title") != null) a.Titulo = TextoDe(e.Hijo("title"), null);
            return a;
        }

        /// <summary>El texto de un título o del nombre de una serie.</summary>
        private static string TextoDe(XElement t, Func<string, Datos> celdas)
        {
            if (t == null) return null;
            XElement rico = t.Todos("rich").FirstOrDefault();
            if (rico != null)
                return string.Join("\n", rico.Hijos("p").Select(q => string.Concat(q.Todos("t").Select(x => x.Value)))).Trim();
            XElement v = t.Todos("v").FirstOrDefault();
            if (v != null) return v.Value;
            XElement f = t.Todos("f").FirstOrDefault();
            if (f != null && celdas != null)
            {
                Datos d = celdas(f.Value);
                if (d != null) return string.Join(" ", d.Textos.Where(x => !string.IsNullOrEmpty(x)));
            }
            return null;
        }

        /// <summary>Lo que Excel dejó en la caché; si no la hay, se lee de las celdas.</summary>
        private static Datos Referencia(XElement e, Func<string, Datos> celdas)
        {
            var d = new Datos();
            if (e == null) return d;
            XElement cache = e.Todos("numCache").Concat(e.Todos("strCache")).Concat(e.Todos("numLit")).Concat(e.Todos("strLit"))
                .Concat(e.Todos("multiLvlStrCache")).FirstOrDefault();
            if (cache == null)
            {
                XElement f = e.Todos("f").FirstOrDefault();
                return (f == null || celdas == null ? null : celdas(f.Value)) ?? d;
            }
            var nivel = cache.Hijo("lvl") ?? cache; // con varios niveles, el de dentro
            var puntos = nivel.Hijos("pt").ToList();
            int n = (int)(cache.Hijo("ptCount") == null ? 0 : cache.Hijo("ptCount").Num("val", 0));
            foreach (XElement p in puntos) n = Math.Max(n, (int)p.Num("idx", 0) + 1);
            n = Math.Min(n, 20000);
            d.Textos = new string[n];
            d.Numeros = new double?[n];
            XElement codigo = cache.Hijo("formatCode");
            if (codigo != null) d.Formato = codigo.Value;
            bool numeros = cache.Name.LocalName.StartsWith("num", StringComparison.Ordinal);
            foreach (XElement p in puntos)
            {
                int i = (int)p.Num("idx", 0);
                if (i < 0 || i >= n) continue;
                XElement v = p.Hijo("v");
                if (v == null) continue;
                double x;
                if (numeros && double.TryParse(v.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out x))
                {
                    d.Numeros[i] = x;
                    d.Textos[i] = Escribir(d.Formato, x);
                }
                else
                    d.Textos[i] = v.Value;
            }
            return d;
        }

        private static string Escribir(string formato, double v)
        {
            Escrito e = QuickLook.Plugin.OfficeFluido.Formato.De(formato ?? "General").Numero(v, false);
            return e.Imposible ? "" : (e.Texto ?? "").Replace('\u2007', ' ').Trim();
        }

        // ------------------------------------------------------------ dibujo

        /// <summary>El dibujo para ese tamaño; se guarda hasta que cambie.</summary>
        public Drawing Hecho(double ancho, double alto)
        {
            var m = new Size(Math.Round(ancho), Math.Round(alto));
            if (_hecho != null && m == _medida)
                return _hecho;
            var g = new DrawingGroup();
            using (DrawingContext dc = g.Open())
            {
                try { Dibujar(dc, m.Width, m.Height); }
                catch (ArgumentException) { } // un valor imposible deja el gráfico a medias
            }
            g.Freeze();
            _medida = m;
            return _hecho = g;
        }

        private Brush Liso(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private FormattedText Letra(string s, double tam, bool negrita = false)
        {
            return new FormattedText(s ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Calibri"), FontStyles.Normal, negrita ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                tam, Liso(_tinta), null, TextFormattingMode.Ideal, 1);
        }

        private static void Poner(DrawingContext dc, FormattedText t, double cx, double cy)
        {
            dc.DrawText(t, new Point(cx - t.Width / 2, cy - t.Height / 2));
        }

        private void Dibujar(DrawingContext dc, double w, double h)
        {
            var todo = new Rect(0, 0, w, h);
            dc.DrawRectangle(_sinFondo ? null : Liso(_fondo), new Pen(Liso(Color.FromRgb(0xD9, 0xD9, 0xD9)), 1), todo);
            if (w < 30 || h < 30)
                return;
            dc.PushClip(new RectangleGeometry(todo));
            if ((_fondo.R + _fondo.G + _fondo.B) / 3 < 100 && !_sinFondo)
                _tinta = Color.FromRgb(0xE0, 0xE0, 0xE0);
            var r = new Rect(8, 8, w - 16, h - 16);
            if (!string.IsNullOrEmpty(_titulo))
            {
                FormattedText t = Letra(_titulo, 18);
                t.MaxTextWidth = r.Width;
                t.MaxTextHeight = Math.Max(20, r.Height * 0.3);
                t.TextAlignment = TextAlignment.Center;
                t.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(t, new Point(r.X, r.Y));
                r = new Rect(r.X, r.Y + t.Height + 8, r.Width, Math.Max(1, r.Height - t.Height - 8));
            }
            var circular = _grupos[0].Clase == Clase.Circular;
            if (_leyenda != null)
                r = Leyenda(dc, r, circular);
            if (circular) Tarta(dc, r);
            else if (_grupos[0].Clase == Clase.Radar) Araña(dc, r);
            else Ejes(dc, r);
            dc.Pop();
        }

        private struct Entrada { public string Nombre; public Color Tinta; public bool Linea; }

        private Rect Leyenda(DrawingContext dc, Rect r, bool circular)
        {
            var v = new List<Entrada>();
            if (circular || (_grupos.Count == 1 && _grupos[0].VariosColores && _grupos[0].Series.Count == 1 && _grupos[0].Clase != Clase.Linea && _grupos[0].Clase != Clase.Dispersion))
            {
                Serie s = _grupos[0].Series[0];
                for (int i = 0; i < Math.Min(60, s.Val.Numeros.Length); i++)
                    v.Add(new Entrada { Nombre = Categoria(s, i), Tinta = TintaPunto(_grupos[0], s, i) });
            }
            else
                foreach (Grupo q in _grupos)
                    foreach (Serie s in q.Series.OrderBy(x => x.Orden))
                        if (!s.SinRelleno)
                            v.Add(new Entrada { Nombre = s.Nombre, Tinta = s.Tinta, Linea = (q.Clase == Clase.Linea || q.Clase == Clase.Radar || q.Clase == Clase.Dispersion) && !s.SinLinea });
            if (v.Count == 0)
                return r;
            var textos = v.Select(e => Letra(e.Nombre, 12)).ToList();
            if (_leyenda == "r" || _leyenda == "l" || _leyenda == "tr")
            {
                double ancho = Math.Min(r.Width * 0.4, textos.Max(t => t.Width) + 20);
                double x = _leyenda == "l" ? r.X : r.Right - ancho;
                double y = r.Y + Math.Max(0, (r.Height - textos.Count * 18) / 2);
                for (int i = 0; i < v.Count && y + 16 <= r.Bottom; i++, y += 18)
                    Muestra(dc, v[i], textos[i], x, y, ancho);
                return new Rect(_leyenda == "l" ? r.X + ancho + 6 : r.X, r.Y, Math.Max(1, r.Width - ancho - 6), r.Height);
            }
            // Arriba o abajo: en filas centradas.
            var filas = new List<List<int>> { new List<int>() };
            double usado = 0;
            for (int i = 0; i < v.Count; i++)
            {
                double a = textos[i].Width + 30;
                if (usado + a > r.Width && filas[filas.Count - 1].Count > 0)
                {
                    filas.Add(new List<int>());
                    usado = 0;
                }
                filas[filas.Count - 1].Add(i);
                usado += a;
            }
            int n = Math.Min(filas.Count, Math.Max(1, (int)(r.Height * 0.35 / 18)));
            double alto = n * 18;
            double yy = _leyenda == "t" ? r.Y : r.Bottom - alto;
            for (int k = 0; k < n; k++, yy += 18)
            {
                double total = filas[k].Sum(i => textos[i].Width + 30);
                double x = r.X + Math.Max(0, (r.Width - total) / 2);
                foreach (int i in filas[k])
                {
                    Muestra(dc, v[i], textos[i], x, yy, textos[i].Width + 30);
                    x += textos[i].Width + 30;
                }
            }
            return new Rect(r.X, _leyenda == "t" ? r.Y + alto + 6 : r.Y, r.Width, Math.Max(1, r.Height - alto - 6));
        }

        private void Muestra(DrawingContext dc, Entrada e, FormattedText t, double x, double y, double ancho)
        {
            if (e.Linea)
                dc.DrawRectangle(Liso(e.Tinta), null, new Rect(x, y + 7, 14, 3));
            else
                dc.DrawRectangle(Liso(e.Tinta), null, new Rect(x + 3, y + 4, 9, 9));
            t.MaxTextWidth = Math.Max(1, ancho - 18);
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(t, new Point(x + 18, y + 8 - t.Height / 2));
        }

        private static string Categoria(Serie s, int i)
        {
            return i < s.Cat.Textos.Length && s.Cat.Textos[i] != null ? s.Cat.Textos[i] : (i + 1).ToString();
        }

        private Color TintaPunto(Grupo q, Serie s, int i)
        {
            if (s.Puntos != null && i < s.Puntos.Length && s.Puntos[i] != null)
                return s.Puntos[i].Value;
            if (q.Clase == Clase.Circular || (q.VariosColores && q.Series.Count == 1))
                return _ciclo != null ? _ciclo(i) : s.Tinta;
            return s.Tinta;
        }

        private Func<int, Color> _ciclo;

        public void Colores(Paleta p)
        {
            _ciclo = i => Ciclo(p, i);
        }

        private string Rotulo(Serie s, int i, double v, double total)
        {
            var partes = new List<string>();
            if (s.NombreSerie) partes.Add(s.Nombre);
            if (s.Categoria) partes.Add(Categoria(s, i));
            if (s.Valor) partes.Add(Escribir(s.FormatoRotulo ?? s.Val.Formato, v));
            if (s.Porcentaje && total > 0) partes.Add(Escribir(s.FormatoRotulo != null && s.FormatoRotulo.Contains("%") ? s.FormatoRotulo : "0%", v / total));
            return string.Join("; ", partes);
        }

        private void Tarta(DrawingContext dc, Rect r)
        {
            Grupo q = _grupos[0];
            var series = q.Agujero > 0 ? q.Series : q.Series.Take(1).ToList();
            bool fuera = series.Any(s => s.Categoria);
            double radio = Math.Max(5, Math.Min(r.Width, r.Height) / 2 * (fuera ? 0.82 : 0.94));
            var centro = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            double dentro = q.Agujero * radio, anillo = (radio - dentro) / series.Count;
            var borde = new Pen(Liso(_sinFondo ? Colors.White : _fondo), 1);
            var rotulos = new List<Tuple<FormattedText, Point>>();
            for (int k = 0; k < series.Count; k++)
            {
                Serie s = series[k];
                double r0 = dentro + anillo * k, r1 = r0 + anillo;
                double total = s.Val.Numeros.Sum(v => v == null ? 0 : Math.Abs(v.Value));
                if (total <= 0) continue;
                double a = q.Giro;
                for (int i = 0; i < s.Val.Numeros.Length; i++)
                {
                    double v = Math.Abs(s.Val.Numeros[i] ?? 0), paso = v / total * 360;
                    if (paso <= 0) continue;
                    var brocha = Liso(TintaPunto(q, s, i));
                    Geometry g;
                    if (paso >= 359.99)
                        g = r0 > 0 ? (Geometry)new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(centro, r1, r1), new EllipseGeometry(centro, r0, r0))
                            : new EllipseGeometry(centro, r1, r1);
                    else
                    {
                        var f = new StreamGeometry();
                        using (StreamGeometryContext c = f.Open())
                        {
                            bool grande = paso > 180;
                            c.BeginFigure(Polar(centro, r1, a), true, true);
                            c.ArcTo(Polar(centro, r1, a + paso), new Size(r1, r1), 0, grande, SweepDirection.Clockwise, true, false);
                            if (r0 > 0)
                            {
                                c.LineTo(Polar(centro, r0, a + paso), true, false);
                                c.ArcTo(Polar(centro, r0, a), new Size(r0, r0), 0, grande, SweepDirection.Counterclockwise, true, false);
                            }
                            else
                                c.LineTo(centro, true, false);
                        }
                        g = f;
                    }
                    dc.DrawGeometry(brocha, borde, g);
                    string texto = Rotulo(s, i, s.Val.Numeros[i] ?? 0, total);
                    if (texto.Length > 0 && paso > 8)
                    {
                        FormattedText t = Letra(texto, 12);
                        Color c = TintaPunto(q, s, i);
                        bool afuera = fuera && r0 == 0;
                        if (!afuera && (c.R * 0.3 + c.G * 0.6 + c.B * 0.1) < 150) t.SetForegroundBrush(Brushes.White);
                        double rr = afuera ? r1 + 12 : r0 > 0 ? (r0 + r1) / 2 : r1 * 0.68;
                        Point p = Polar(centro, rr, a + paso / 2);
                        if (afuera) p.X += Math.Sign(p.X - centro.X) * t.Width / 2;
                        rotulos.Add(Tuple.Create(t, p));
                    }
                    a += paso;
                }
            }
            foreach (var t in rotulos)
                Poner(dc, t.Item1, t.Item2.X, t.Item2.Y);
        }

        /// <summary>Ángulo en grados desde las doce, como las agujas del reloj.</summary>
        private static Point Polar(Point c, double r, double grados)
        {
            double a = grados * Math.PI / 180;
            return new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
        }

        private struct Escala
        {
            public double Min, Max, Paso;
            public bool Log;

            public double Parte(double v)
            {
                if (Log)
                    return v <= 0 ? 0 : (Math.Log10(v) - Math.Log10(Min)) / (Math.Log10(Max) - Math.Log10(Min));
                return (v - Min) / (Max - Min);
            }

            public IEnumerable<double> Marcas()
            {
                if (Log)
                {
                    for (double v = Min; v <= Max * 1.0001; v *= Paso) yield return v;
                    yield break;
                }
                int n = (int)Math.Round((Max - Min) / Paso);
                for (int i = 0; i <= Math.Min(n, 200); i++)
                {
                    double v = Min + i * Paso;
                    yield return Math.Abs(v) < Paso * 1e-9 ? 0 : v;
                }
            }
        }

        /// <summary>Los límites y el paso, parecidos a los automáticos de Excel.</summary>
        private static Escala Graduar(double min, double max, Eje eje, bool desdeCero, double largo)
        {
            if (min > max) { min = 0; max = 1; }
            if (eje.LogBase > 1)
            {
                double b = eje.LogBase;
                double lo = eje.Min ?? Math.Pow(b, Math.Floor(Math.Log(min > 0 ? min : 1, b)));
                double hi = eje.Max ?? Math.Pow(b, Math.Ceiling(Math.Log(max > 0 ? max : b, b)));
                return new Escala { Min = lo, Max = hi > lo ? hi : lo * b, Paso = b, Log = true };
            }
            if (desdeCero || (min >= 0 && min < max * 5 / 6)) min = Math.Min(0, min);
            if (desdeCero || (max <= 0 && max > min * 5 / 6)) max = Math.Max(0, max);
            if (max == min) { max = min + (min == 0 ? 1 : Math.Abs(min) * 0.5); }
            double alto = max > 0 ? max + (max - min) * 0.05 : max, bajo = min < 0 ? min - (max - min) * 0.05 : min;
            if (eje.Max != null) alto = eje.Max.Value;
            if (eje.Min != null) bajo = eje.Min.Value;
            if (alto <= bajo) alto = bajo + 1;
            double paso = eje.Paso ?? 0;
            if (paso <= 0)
            {
                double crudo = (alto - bajo) / Math.Max(2, Math.Min(10, largo / 32));
                double m = Math.Pow(10, Math.Floor(Math.Log10(crudo)));
                paso = m * (crudo / m <= 1 ? 1 : crudo / m <= 2 ? 2 : crudo / m <= 5 ? 5 : 10);
            }
            if (eje.Min == null) bajo = Math.Floor(bajo / paso + 1e-9) * paso;
            if (eje.Max == null) alto = Math.Ceiling(alto / paso - 1e-9) * paso;
            if (alto <= bajo) alto = bajo + paso;
            return new Escala { Min = bajo, Max = alto, Paso = paso };
        }

        private void Limites(bool secundario, out double min, out double max)
        {
            min = double.MaxValue;
            max = double.MinValue;
            foreach (Grupo q in _grupos.Where(x => x.Secundario == secundario))
            {
                if (q.PorCien)
                {
                    min = Math.Min(min, q.Series.Any(s => s.Val.Numeros.Any(v => v < 0)) ? -1 : 0);
                    max = Math.Max(max, 1);
                }
                else if (q.Apilado)
                {
                    int n = q.Series.Max(s => s.Val.Numeros.Length);
                    for (int i = 0; i < n; i++)
                    {
                        double mas = 0, menos = 0;
                        foreach (Serie s in q.Series)
                        {
                            double v = i < s.Val.Numeros.Length ? s.Val.Numeros[i] ?? 0 : 0;
                            if (v > 0) mas += v; else menos += v;
                        }
                        min = Math.Min(min, menos < 0 ? menos : mas);
                        max = Math.Max(max, mas > 0 ? mas : menos);
                    }
                }
                else
                    foreach (Serie s in q.Series)
                        foreach (double? v in s.Val.Numeros)
                            if (v != null) { min = Math.Min(min, v.Value); max = Math.Max(max, v.Value); }
            }
        }

        private void Ejes(DrawingContext dc, Rect r)
        {
            bool dispersion = _grupos.All(q => q.Clase == Clase.Dispersion);
            bool acostado = _grupos.Any(q => q.Clase == Clase.Barra && q.Acostado);
            bool hayBarras = _grupos.Any(q => q.Clase == Clase.Barra);
            bool haySegundo = _grupos.Any(q => q.Secundario);
            var rayas = new Pen(Liso(Color.FromArgb(0x60, 0x90, 0x90, 0x90)), 1);
            var eje = new Pen(Liso(Color.FromRgb(0xA6, 0xA6, 0xA6)), 1);

            // Títulos de los ejes: el de categorías abajo y el de valores de lado (al revés si las barras van acostadas).
            string abajo = acostado ? _valores.Titulo : _categorias.Titulo, lado = acostado ? _categorias.Titulo : _valores.Titulo;
            if (!string.IsNullOrEmpty(lado))
            {
                FormattedText t = Letra(lado, 13);
                dc.PushTransform(new RotateTransform(-90, r.X + t.Height / 2, r.Y + r.Height / 2));
                Poner(dc, t, r.X + t.Height / 2, r.Y + r.Height / 2);
                dc.Pop();
                r = new Rect(r.X + t.Height + 4, r.Y, Math.Max(1, r.Width - t.Height - 4), r.Height);
            }
            if (!string.IsNullOrEmpty(abajo))
            {
                FormattedText t = Letra(abajo, 13);
                Poner(dc, t, r.X + r.Width / 2, r.Bottom - t.Height / 2);
                r.Height = Math.Max(1, r.Height - t.Height - 4);
            }

            int n = 0;
            Serie conCat = null;
            foreach (Grupo q in _grupos)
                foreach (Serie s in q.Series)
                {
                    n = Math.Max(n, s.Val.Numeros.Length);
                    if (conCat == null && s.Cat.Textos.Length > 0) conCat = s;
                }
            if (n == 0) return;
            conCat = conCat ?? _grupos[0].Series[0];
            var categorias = Enumerable.Range(0, Math.Min(n, 2000)).Select(i => Categoria(conCat, i)).ToArray();

            double min, max, min2 = 0, max2 = 1;
            Limites(false, out min, out max);
            if (haySegundo) Limites(true, out min2, out max2);
            double largo = acostado ? r.Width : r.Height;
            Escala v1 = Graduar(min, max, _valores, hayBarras || _grupos.Any(q => q.Clase == Clase.Area), largo);
            Escala v2 = haySegundo ? Graduar(min2, max2, _segundo, false, largo) : v1;
            bool porcien = _grupos.Any(q => q.PorCien && !q.Secundario);
            if (porcien && _valores.Max == null && _valores.Min == null)
                v1 = new Escala { Min = Math.Min(0, min), Max = 1, Paso = _valores.Paso ?? (largo < 130 ? 0.25 : largo < 220 ? 0.2 : 0.1) };
            string formato = _valores.Formato ?? (porcien ? "0%" : _grupos.First().Series[0].Val.Formato);
            string formato2 = _segundo.Formato ?? (haySegundo ? _grupos.First(q => q.Secundario).Series[0].Val.Formato : formato);

            // Eje X numérico de las dispersiones.
            Escala ex = new Escala { Min = 0, Max = 1, Paso = 1 };
            string formatoX = "General";
            if (dispersion)
            {
                var xs = _grupos.SelectMany(q => q.Series).SelectMany(s => Enumerable.Range(0, s.Val.Numeros.Length)
                    .Select(i => i < s.X.Numeros.Length && s.X.Numeros[i] != null ? s.X.Numeros[i].Value : i + 1.0)).ToList();
                ex = Graduar(xs.Min(), xs.Max(), _categorias, false, r.Width);
                Datos conX = _grupos.SelectMany(q => q.Series).Select(s => s.X).FirstOrDefault(d => d.Numeros.Length > 0);
                formatoX = _categorias.Formato ?? (conX == null ? "General" : conX.Formato);
            }

            var marcas1 = v1.Marcas().Select(v => Letra(Escribir(formato, v), 12)).ToList();
            double anchoValores = _valores.Visible ? marcas1.Max(t => t.Width) + 6 : 0;
            double ancho2 = haySegundo && _segundo.Visible ? v2.Marcas().Max(v => Letra(Escribir(formato2, v), 12).Width) + 6 : 0;
            double anchoCats = _categorias.Visible ? Math.Min(r.Width * 0.4, categorias.Max(c => Letra(c, 12).Width) + 6) : 0;

            Rect p;
            bool girar = false;
            double altoCats = 0;
            if (acostado)
                p = new Rect(r.X + anchoCats, r.Y + 2, Math.Max(1, r.Width - anchoCats - 10), Math.Max(1, r.Height - (_valores.Visible ? 18 : 2)));
            else
            {
                double aw = Math.Max(1, r.Width - anchoValores - ancho2);
                if (_categorias.Visible)
                {
                    double mayor = dispersion ? 0 : categorias.Max(c => Letra(c, 12).Width);
                    girar = !dispersion && mayor > aw / n - 4 && n <= aw / 16;
                    altoCats = girar ? Math.Min(r.Height * 0.35, mayor * 0.71 + 14) : 18;
                }
                p = new Rect(r.X + anchoValores, r.Y + 7, aw, Math.Max(1, r.Height - 7 - altoCats));
                // En las áreas la primera y la última categoría van en los extremos: hace falta sitio para su nombre.
                if (!dispersion && _categorias.Visible && _grupos.All(q => q.Clase == Clase.Area) && p.Width > 80)
                    p = new Rect(p.X + 6, p.Y, p.Width - 24, p.Height);
            }

            // Rayas y números del eje de valores.
            Func<Escala, Eje, double, double> pos = (s, a, v) =>
            {
                double k = s.Parte(v);
                if (a.Inverso) k = 1 - k;
                return acostado ? p.X + k * p.Width : p.Bottom - k * p.Height;
            };
            int m = 0;
            foreach (double v in v1.Marcas())
            {
                double c = pos(v1, _valores, v);
                if (_valores.Rayas)
                    dc.DrawLine(rayas, acostado ? new Point(c, p.Top) : new Point(p.Left, c), acostado ? new Point(c, p.Bottom) : new Point(p.Right, c));
                if (_valores.Visible)
                {
                    FormattedText t = marcas1[m];
                    if (acostado) Poner(dc, t, c, p.Bottom + 10);
                    else dc.DrawText(t, new Point(p.Left - 5 - t.Width, c - t.Height / 2));
                }
                m++;
            }
            if (haySegundo && _segundo.Visible && !acostado)
                foreach (double v in v2.Marcas())
                {
                    FormattedText t = Letra(Escribir(formato2, v), 12);
                    dc.DrawText(t, new Point(p.Right + 5, pos(v2, _segundo, v) - t.Height / 2));
                }

            // Categorías.
            bool barrasEnMedio = hayBarras || n == 1;
            Func<int, double> centro = i =>
            {
                double largoCat = acostado ? p.Height : p.Width;
                double k = barrasEnMedio || _grupos.All(q => q.Clase != Clase.Area) ? (i + 0.5) / n : (n == 1 ? 0.5 : (double)i / (n - 1));
                // En las barras acostadas Excel pone la primera categoría abajo.
                if (acostado ? !_categorias.Inverso : _categorias.Inverso) k = 1 - k;
                return (acostado ? p.Y : p.X) + k * largoCat;
            };
            if (dispersion)
            {
                foreach (double v in ex.Marcas())
                {
                    double x = p.X + ex.Parte(v) * p.Width;
                    if (_categorias.Rayas) dc.DrawLine(rayas, new Point(x, p.Top), new Point(x, p.Bottom));
                    if (_categorias.Visible) Poner(dc, Letra(Escribir(formatoX, v), 12), x, p.Bottom + 10);
                }
            }
            else if (_categorias.Visible)
            {
                double paso = (acostado ? p.Height : p.Width) / n;
                int cada = Math.Max(1, (int)Math.Ceiling((acostado || girar ? 15 : 40) / paso));
                for (int i = 0; i < categorias.Length; i += cada)
                {
                    FormattedText t = Letra(categorias[i], 12);
                    t.MaxLineCount = 1;
                    t.Trimming = TextTrimming.CharacterEllipsis;
                    double c = centro(i);
                    if (acostado)
                    {
                        t.MaxTextWidth = Math.Max(1, anchoCats - 6);
                        dc.DrawText(t, new Point(p.Left - 5 - Math.Min(t.Width, t.MaxTextWidth), c - t.Height / 2));
                    }
                    else if (girar)
                    {
                        t.MaxTextWidth = Math.Max(1, (altoCats - 10) * 1.4);
                        dc.PushTransform(new RotateTransform(-45, c, p.Bottom + 6));
                        dc.DrawText(t, new Point(c - t.Width, p.Bottom + 6 - t.Height / 2));
                        dc.Pop();
                    }
                    else
                    {
                        t.MaxTextWidth = Math.Max(1, paso * cada - 2);
                        t.TextAlignment = TextAlignment.Center;
                        dc.DrawText(t, new Point(c - t.MaxTextWidth / 2, p.Bottom + 3));
                    }
                }
            }
            double cero = pos(v1, _valores, Math.Max(v1.Min, Math.Min(v1.Max, v1.Log ? v1.Min : 0)));
            dc.DrawLine(eje, acostado ? new Point(cero, p.Top) : new Point(p.Left, cero), acostado ? new Point(cero, p.Bottom) : new Point(p.Right, cero));

            // Las series: primero las áreas, encima las barras y al final las líneas.
            var rotulos = new List<Tuple<FormattedText, Point>>();
            dc.PushClip(new RectangleGeometry(new Rect(p.X - 6, p.Y - 6, p.Width + 12, p.Height + 12)));
            foreach (Grupo q in _grupos.OrderBy(x => x.Clase == Clase.Area ? 0 : x.Clase == Clase.Barra ? 1 : 2))
            {
                Escala v = q.Secundario ? v2 : v1;
                Eje a = q.Secundario ? _segundo : _valores;
                var series = q.Series.OrderBy(s => s.Orden).ToList();
                var mas = new double[n];
                var menos = new double[n];
                var totales = new double[n];
                if (q.PorCien)
                    foreach (Serie s in series)
                        for (int i = 0; i < s.Val.Numeros.Length && i < n; i++)
                            totales[i] += Math.Abs(s.Val.Numeros[i] ?? 0);
                Func<Serie, int, double?> valor = (s, i) =>
                {
                    double? y = i < s.Val.Numeros.Length ? s.Val.Numeros[i] : null;
                    if (y != null && q.PorCien) y = totales[i] > 0 ? y / totales[i] : 0;
                    return y;
                };
                if (q.Clase == Clase.Barra)
                {
                    double cat = (acostado ? p.Height : p.Width) / n;
                    int juntas = q.Apilado ? 1 : series.Count;
                    double solape = q.Apilado ? 0 : Math.Max(-1, Math.Min(1, q.Solape / 100));
                    double barra = cat / (juntas - (juntas - 1) * solape + q.Hueco / 100);
                    double grupo = barra * (juntas - (juntas - 1) * solape);
                    for (int k = 0; k < series.Count; k++)
                    {
                        Serie s = series[k];
                        for (int i = 0; i < n && i < 2000; i++)
                        {
                            double? y = valor(s, i);
                            if (y == null) continue;
                            double de = 0, hasta = y.Value;
                            if (q.Apilado)
                            {
                                double[] pila = y >= 0 ? mas : menos;
                                de = pila[i];
                                hasta = pila[i] += y.Value;
                            }
                            double c0 = pos(v, a, v.Log ? (de > 0 ? de : v.Min) : Math.Max(v.Min, Math.Min(v.Max, de)));
                            double c1 = pos(v, a, Math.Max(v.Min, Math.Min(v.Max, hasta)));
                            // En las barras acostadas la primera serie queda abajo.
                            int kk = q.Apilado ? 0 : acostado && !_categorias.Inverso ? juntas - 1 - k : k;
                            double o = centro(i) - grupo / 2 + kk * barra * (1 - solape);
                            Rect caja = acostado
                                ? new Rect(Math.Min(c0, c1), o, Math.Abs(c1 - c0), Math.Max(0.5, barra))
                                : new Rect(o, Math.Min(c0, c1), Math.Max(0.5, barra), Math.Abs(c1 - c0));
                            Color tinta = TintaPunto(q, s, i);
                            if (!s.SinRelleno)
                                dc.DrawRectangle(Liso(tinta), null, caja);
                            string texto = Rotulo(s, i, y.Value, q.PorCien ? 1 : 0);
                            if (texto.Length > 0 && !s.SinRelleno)
                            {
                                FormattedText t = Letra(texto, 11);
                                var donde = new Point(caja.X + caja.Width / 2, caja.Y + caja.Height / 2);
                                if (q.Apilado)
                                {
                                    if ((tinta.R * 0.3 + tinta.G * 0.6 + tinta.B * 0.1) < 150) t.SetForegroundBrush(Brushes.White);
                                }
                                else if (acostado) donde.X = y >= 0 ? caja.Right + t.Width / 2 + 3 : caja.Left - t.Width / 2 - 3;
                                else donde.Y = y >= 0 ? caja.Top - t.Height / 2 : caja.Bottom + t.Height / 2;
                                rotulos.Add(Tuple.Create(t, donde));
                            }
                        }
                    }
                    continue;
                }
                var acumulado = new double[n];
                foreach (Serie s in series)
                {
                    var puntos = new List<Point?>();
                    var suelo = new List<Point>();
                    for (int i = 0; i < Math.Min(s.Val.Numeros.Length, 5000); i++)
                    {
                        double? y = valor(s, i);
                        double x = dispersion ? p.X + ex.Parte(i < s.X.Numeros.Length && s.X.Numeros[i] != null ? s.X.Numeros[i].Value : i + 1.0) * p.Width : centro(i);
                        double debajo = q.Apilado ? acumulado[i] : 0;
                        if (q.Apilado) { if (y != null || q.Clase == Clase.Area) y = acumulado[i] += y ?? 0; }
                        if (q.Clase == Clase.Area)
                        {
                            y = y ?? 0;
                            suelo.Add(new Point(x, pos(v, a, Math.Max(v.Min, Math.Min(v.Max, debajo)))));
                        }
                        puntos.Add(y == null ? (Point?)null : new Point(x, pos(v, a, y.Value)));
                    }
                    if (q.Clase == Clase.Area)
                    {
                        if (puntos.Count == 0 || s.SinRelleno) continue;
                        var f = new StreamGeometry();
                        using (StreamGeometryContext c = f.Open())
                        {
                            c.BeginFigure(puntos[0].Value, true, true);
                            c.PolyLineTo(puntos.Skip(1).Select(z => z.Value).Concat(Enumerable.Reverse(suelo)).ToList(), true, false);
                        }
                        var relleno = new SolidColorBrush(s.Tinta) { Opacity = q.Apilado || series.Count == 1 ? 1 : 0.8 };
                        relleno.Freeze();
                        dc.DrawGeometry(relleno, null, f);
                    }
                    else
                    {
                        if (!s.SinLinea)
                            Trazar(dc, new Pen(Liso(s.Tinta), Math.Min(8, s.Grosor)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, puntos, s.Suave);
                        if (s.Marcas && puntos.Count <= 400)
                        {
                            double grande = s.Tam.Numeros.Max(z => z) ?? 0;
                            for (int i = 0; i < puntos.Count; i++)
                                if (puntos[i] != null)
                                {
                                    double radio = grande > 0 && i < s.Tam.Numeros.Length ? Math.Sqrt(Math.Abs(s.Tam.Numeros[i] ?? 0) / grande) * Math.Min(p.Width, p.Height) / 10 : 3.5;
                                    dc.DrawEllipse(Liso(TintaPunto(q, s, i)), null, puntos[i].Value, radio, radio);
                                }
                        }
                    }
                    for (int i = 0; i < puntos.Count; i++)
                    {
                        double? y = valor(s, i);
                        if (puntos[i] == null || y == null) continue;
                        string texto = Rotulo(s, i, y.Value, q.PorCien ? 1 : 0);
                        if (texto.Length == 0) continue;
                        FormattedText t = Letra(texto, 11);
                        rotulos.Add(Tuple.Create(t, new Point(puntos[i].Value.X, puntos[i].Value.Y - t.Height / 2 - 4)));
                    }
                }
            }
            dc.Pop();
            foreach (var t in rotulos.Take(600))
                Poner(dc, t.Item1, t.Item2.X, t.Item2.Y);
        }

        private static void Trazar(DrawingContext dc, Pen pluma, List<Point?> puntos, bool suave)
        {
            var f = new StreamGeometry();
            using (StreamGeometryContext c = f.Open())
            {
                int i = 0;
                while (i < puntos.Count)
                {
                    if (puntos[i] == null) { i++; continue; }
                    var t = new List<Point>();
                    while (i < puntos.Count && puntos[i] != null) t.Add(puntos[i++].Value);
                    c.BeginFigure(t[0], false, false);
                    for (int k = 0; k + 1 < t.Count; k++)
                    {
                        if (!suave) { c.LineTo(t[k + 1], true, true); continue; }
                        Point a = t[Math.Max(0, k - 1)], b = t[k], d = t[k + 1], e = t[Math.Min(t.Count - 1, k + 2)];
                        c.BezierTo(new Point(b.X + (d.X - a.X) / 6, b.Y + (d.Y - a.Y) / 6), new Point(d.X - (e.X - b.X) / 6, d.Y - (e.Y - b.Y) / 6), d, true, true);
                    }
                }
            }
            dc.DrawGeometry(null, pluma, f);
        }

        private void Araña(DrawingContext dc, Rect r)
        {
            var series = _grupos.SelectMany(q => q.Series).ToList();
            int n = series.Max(s => s.Val.Numeros.Length);
            if (n < 3) return;
            double min, max;
            Limites(false, out min, out max);
            double radio = Math.Max(5, Math.Min(r.Width, r.Height) / 2 - 20);
            var centro = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            Escala v = Graduar(min, max, _valores, true, radio * 2);
            var rayas = new Pen(Liso(Color.FromArgb(0x60, 0x90, 0x90, 0x90)), 1);
            foreach (double m in v.Marcas())
            {
                var t = new List<Point?>();
                for (int i = 0; i <= n; i++) t.Add(Polar(centro, radio * v.Parte(m), 360.0 * i / n));
                Trazar(dc, rayas, t, false);
            }
            for (int i = 0; i < n; i++)
            {
                dc.DrawLine(rayas, centro, Polar(centro, radio, 360.0 * i / n));
                Point p = Polar(centro, radio + 12, 360.0 * i / n);
                FormattedText t = Letra(Categoria(series[0], i), 12);
                Poner(dc, t, p.X + Math.Sign(Math.Round(p.X - centro.X)) * t.Width / 2, p.Y);
            }
            if (_valores.Visible)
            {
                string formato = _valores.Formato ?? series[0].Val.Formato;
                foreach (double m in v.Marcas())
                {
                    FormattedText t = Letra(Escribir(formato, m), 10);
                    dc.DrawText(t, new Point(centro.X - t.Width - 3, centro.Y - radio * v.Parte(m) - t.Height / 2));
                }
            }
            foreach (Serie s in series)
            {
                var t = new List<Point?>();
                for (int i = 0; i <= n; i++)
                {
                    double? y = i % n < s.Val.Numeros.Length ? s.Val.Numeros[i % n] : null;
                    t.Add(y == null ? (Point?)null : Polar(centro, radio * v.Parte(y.Value), 360.0 * i / n));
                }
                Trazar(dc, new Pen(Liso(s.Tinta), 2.5), t, false);
            }
        }
    }
}
