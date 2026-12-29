using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>Los colores del libro: tema, paleta antigua y colores directos, con su matiz.</summary>
    internal sealed class Paleta
    {
        private static readonly int[] Antigua =
        {
            0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
            0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
            0x800000, 0x008000, 0x000080, 0x808000, 0x800080, 0x008080, 0xC0C0C0, 0x808080,
            0x9999FF, 0x993366, 0xFFFFCC, 0xCCFFFF, 0x660066, 0xFF8080, 0x0066CC, 0xCCCCFF,
            0x000080, 0xFF00FF, 0xFFFF00, 0x00FFFF, 0x800080, 0x800000, 0x008080, 0x0000FF,
            0x00CCFF, 0xCCFFFF, 0xCCFFCC, 0xFFFF99, 0x99CCFF, 0xFF99CC, 0xCC99FF, 0xFFCC99,
            0x3366FF, 0x33CCCC, 0x99CC00, 0xFFCC00, 0xFF9900, 0xFF6600, 0x666699, 0x969696,
            0x003366, 0x339966, 0x003300, 0x333300, 0x993300, 0x993366, 0x333399, 0x333333
        };

        /// <summary>Claro 1, oscuro 1, claro 2, oscuro 2, seis énfasis y dos de enlaces: el orden de las celdas.</summary>
        private readonly Color[] _tema =
        {
            Colors.White, Colors.Black, Rgb(0xE7E6E6), Rgb(0x44546A), Rgb(0x4472C4), Rgb(0xED7D31), Rgb(0xA5A5A5),
            Rgb(0xFFC000), Rgb(0x5B9BD5), Rgb(0x70AD47), Rgb(0x0563C1), Rgb(0x954F72)
        };

        private static readonly string[] Orden = { "lt1", "dk1", "lt2", "dk2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink" };

        private Color[] _propia;

        public static Color Rgb(int v)
        {
            return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }

        public static Color Indexado(int n)
        {
            return n >= 0 && n < Antigua.Length ? Rgb(Antigua[n]) : Colors.Black;
        }

        public Color Tema(int n, double matiz)
        {
            return Matizar(n >= 0 && n < _tema.Length ? _tema[n] : Colors.Black, matiz);
        }

        public void LeerTema(XDocument x)
        {
            XElement e = x == null ? null : x.Descendants().FirstOrDefault(d => d.Name.LocalName == "clrScheme");
            if (e == null)
                return;
            foreach (XElement c in e.Elements())
            {
                int n = Array.IndexOf(Orden, c.Name.LocalName);
                XElement v = c.Elements().FirstOrDefault();
                Color? k = v == null ? null : Hex((string)v.Attribute("lastClr") ?? (string)v.Attribute("val"));
                if (n >= 0 && k != null)
                    _tema[n] = k.Value;
            }
        }

        public void LeerIndexados(XElement colores)
        {
            XElement i = colores == null ? null : colores.Hijo("indexedColors");
            if (i != null)
                _propia = i.Elements().Select(c => Hex((string)c.Attribute("rgb")) ?? Colors.Black).ToArray();
        }

        public static Color? Hex(string s)
        {
            int v;
            if (s == null || s.Length < 6 || !int.TryParse(s.Substring(s.Length - 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                return null;
            return Rgb(v);
        }

        /// <summary>Un color de una hoja de estilos; null si es el automático o no hay.</summary>
        public Color? Leer(XElement e)
        {
            if (e == null || e.Atr("auto") == "1")
                return null;
            double matiz = e.Num("tint", 0);
            if (e.Attribute("rgb") != null)
            {
                Color? c = Hex(e.Atr("rgb"));
                return c == null ? (Color?)null : Matizar(c.Value, matiz);
            }
            if (e.Attribute("theme") != null)
                return Tema((int)e.Num("theme", 0), matiz);
            if (e.Attribute("indexed") != null)
            {
                int n = (int)e.Num("indexed", 0);
                if (n >= 64)
                    return null;
                return Matizar(_propia != null && n < _propia.Length ? _propia[n] : Indexado(n), matiz);
            }
            return null;
        }

        /// <summary>Un color de un dibujo (DrawingML).</summary>
        public Color? Dibujo(XElement e)
        {
            if (e == null)
                return null;
            Color? c = null;
            if (e.Name.LocalName == "srgbClr") c = Hex(e.Atr("val"));
            else if (e.Name.LocalName == "sysClr") c = Hex(e.Atr("lastClr"));
            else if (e.Name.LocalName == "schemeClr")
            {
                string v = e.Atr("val");
                v = v == "bg1" ? "lt1" : v == "tx1" ? "dk1" : v == "bg2" ? "lt2" : v == "tx2" ? "dk2" : v;
                int n = Array.IndexOf(Orden, v);
                if (n >= 0) c = _tema[n];
            }
            if (c == null)
                return null;
            XElement mod = e.Hijo("lumMod"), mas = e.Hijo("lumOff");
            if (mod != null || mas != null)
            {
                double h, s, l;
                AHsl(c.Value, out h, out s, out l);
                l = l * (mod == null ? 1 : mod.Num("val", 100000) / 100000) + (mas == null ? 0 : mas.Num("val", 0) / 100000);
                c = DeHsl(h, s, Math.Max(0, Math.Min(1, l)));
            }
            return c;
        }

        public static Color Matizar(Color c, double t)
        {
            if (t == 0)
                return c;
            double h, s, l;
            AHsl(c, out h, out s, out l);
            l = t < 0 ? l * (1 + t) : l * (1 - t) + t;
            return DeHsl(h, s, Math.Max(0, Math.Min(1, l)));
        }

        public static Color Mezclar(Color a, Color b, double k)
        {
            return Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * k), (byte)Math.Round(a.G + (b.G - a.G) * k), (byte)Math.Round(a.B + (b.B - a.B) * k));
        }

        private static void AHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            l = (max + min) / 2;
            h = s = 0;
            if (d == 0)
                return;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h /= 6;
        }

        private static Color DeHsl(double h, double s, double l)
        {
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            return Color.FromRgb(Canal(p, q, h + 1 / 3.0), Canal(p, q, h), Canal(p, q, h - 1 / 3.0));
        }

        private static byte Canal(double p, double q, double t)
        {
            if (t < 0) t++;
            if (t > 1) t--;
            double v = t < 1 / 6.0 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p;
            return (byte)Math.Round(v * 255);
        }
    }

    internal static class Xml
    {
        public static XElement Hijo(this XElement e, string nombre)
        {
            return e == null ? null : e.Elements().FirstOrDefault(x => x.Name.LocalName == nombre);
        }

        public static IEnumerable<XElement> Hijos(this XElement e, string nombre)
        {
            return e == null ? Enumerable.Empty<XElement>() : e.Elements().Where(x => x.Name.LocalName == nombre);
        }

        public static IEnumerable<XElement> Todos(this XElement e, string nombre)
        {
            return e == null ? Enumerable.Empty<XElement>() : e.Descendants().Where(x => x.Name.LocalName == nombre);
        }

        /// <summary>El atributo, sin mirar el espacio de nombres (r:id, id…).</summary>
        public static string Atr(this XElement e, string nombre)
        {
            if (e == null)
                return null;
            XAttribute a = e.Attribute(nombre) ?? e.Attributes().FirstOrDefault(x => x.Name.LocalName == nombre && !x.IsNamespaceDeclaration);
            return a == null ? null : a.Value;
        }

        public static double Num(this XElement e, string nombre, double defecto)
        {
            double v;
            string s = e.Atr(nombre);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : defecto;
        }

        public static bool Si(this XElement e, string nombre, bool defecto)
        {
            string s = e.Atr(nombre);
            return s == null ? defecto : s == "1" || s == "true" || s == "on";
        }

        /// <summary>Una marca como &lt;b/&gt; o &lt;b val="0"/&gt;.</summary>
        public static bool? Marca(this XElement e, string nombre)
        {
            XElement h = e.Hijo(nombre);
            return h == null ? (bool?)null : h.Si("val", true);
        }
    }

    internal sealed class Fuente
    {
        public string Nombre = "Calibri";
        public double Puntos = 11;
        public bool Negrita, Cursiva, Tachada;
        /// <summary>0 = no, 1 = sencillo, 2 = doble.</summary>
        public int Subrayado;
        /// <summary>1 = superíndice, -1 = subíndice.</summary>
        public int Altura;
        public Color? Tinta;

        private Typeface _tipo;

        public Typeface Tipo
        {
            get
            {
                if (_tipo == null)
                    _tipo = new Typeface(new FontFamily(Nombre), Cursiva ? FontStyles.Italic : FontStyles.Normal,
                        Negrita ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                return _tipo;
            }
        }

        /// <summary>Altura en píxeles con la escala aplicada.</summary>
        public double Em(double z)
        {
            return Math.Max(1, Puntos * 96 / 72 * z * (Altura != 0 ? 0.65 : 1));
        }

        public Fuente Copia()
        {
            var f = (Fuente)MemberwiseClone();
            f._tipo = null;
            return f;
        }

        public static Fuente Leer(XElement e, Paleta p, Fuente de)
        {
            Fuente f = de == null ? new Fuente() : de.Copia();
            if (e == null)
                return f;
            XElement n = e.Hijo("name") ?? e.Hijo("rFont");
            if (n != null) f.Nombre = n.Atr("val") ?? f.Nombre;
            XElement t = e.Hijo("sz");
            if (t != null) f.Puntos = t.Num("val", f.Puntos);
            f.Negrita = e.Marca("b") ?? f.Negrita;
            f.Cursiva = e.Marca("i") ?? f.Cursiva;
            f.Tachada = e.Marca("strike") ?? f.Tachada;
            XElement u = e.Hijo("u");
            if (u != null)
            {
                string v = u.Atr("val") ?? "single";
                f.Subrayado = v == "none" ? 0 : v.StartsWith("double", StringComparison.Ordinal) ? 2 : 1;
            }
            XElement a = e.Hijo("vertAlign");
            if (a != null) f.Altura = a.Atr("val") == "superscript" ? 1 : a.Atr("val") == "subscript" ? -1 : 0;
            if (e.Hijo("color") != null) f.Tinta = p.Leer(e.Hijo("color"));
            return f;
        }
    }

    internal struct Borde
    {
        /// <summary>0 = sin borde; grosor en píxeles: 1, 2 o 3 (el doble).</summary>
        public int Grosor;
        public bool Doble;
        /// <summary>0 = continuo, 1 = rayas, 2 = puntos.</summary>
        public int Trazo;
        public Color Tinta;

        public Borde(int grosor, Color tinta)
        {
            Grosor = grosor;
            Tinta = tinta;
            Doble = false;
            Trazo = 0;
        }

        public static Borde Leer(XElement e, Paleta p)
        {
            var b = new Borde();
            string s = e.Atr("style");
            if (s == null || s == "none")
                return b;
            b.Tinta = p.Leer(e.Hijo("color")) ?? Colors.Black;
            b.Grosor = s == "thick" ? 3 : s == "double" ? 3 : s.StartsWith("medium", StringComparison.Ordinal) || s == "slantDashDot" ? 2 : 1;
            b.Doble = s == "double";
            b.Trazo = s == "hair" || s == "dotted" ? 2 : s.IndexOf("dash", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0;
            return b;
        }
    }

    internal sealed class Bordes
    {
        public static readonly Bordes Ninguno = new Bordes();
        public Borde Izq, Der, Arr, Aba, Diag;
        public bool DiagSube, DiagBaja;

        public static Bordes Leer(XElement e, Paleta p)
        {
            if (e == null)
                return Ninguno;
            return new Bordes
            {
                Izq = Borde.Leer(e.Hijo("left") ?? e.Hijo("start"), p),
                Der = Borde.Leer(e.Hijo("right") ?? e.Hijo("end"), p),
                Arr = Borde.Leer(e.Hijo("top"), p),
                Aba = Borde.Leer(e.Hijo("bottom"), p),
                Diag = Borde.Leer(e.Hijo("diagonal"), p),
                DiagSube = e.Si("diagonalUp", false),
                DiagBaja = e.Si("diagonalDown", false)
            };
        }

        /// <summary>Estos bordes, y donde no haya, los otros.</summary>
        public Bordes Sobre(Bordes o)
        {
            return new Bordes
            {
                Izq = Izq.Grosor > 0 ? Izq : o.Izq,
                Der = Der.Grosor > 0 ? Der : o.Der,
                Arr = Arr.Grosor > 0 ? Arr : o.Arr,
                Aba = Aba.Grosor > 0 ? Aba : o.Aba,
                Diag = Diag,
                DiagSube = DiagSube,
                DiagBaja = DiagBaja
            };
        }
    }

    internal enum Lado { General, Izquierda, Centro, Derecha, Relleno, CentroSeleccion, Distribuido }

    /// <summary>Lo que cambia un formato condicional o un estilo de tabla.</summary>
    internal sealed class Retoque
    {
        public Brush Fondo;
        public Color? Tinta;
        public bool? Negrita, Cursiva, Tachada;
        public bool Subrayado;
        public Bordes Bordes = Bordes.Ninguno;
    }

    internal sealed class Estilo
    {
        public Fuente Fuente = new Fuente();
        public Brush Fondo;
        public Bordes Bordes = Bordes.Ninguno;
        public Formato Formato = Formato.De("General");
        public Lado Horizontal;
        /// <summary>0 = arriba, 1 = centro, 2 = abajo.</summary>
        public int Vertical = 2;
        public bool Ajustar, Encoger;
        public int Sangria, Giro;

        private Dictionary<Tuple<Retoque, bool>, Estilo> _con;

        /// <summary>Este estilo con un retoque: por debajo (tablas) o por encima (formato condicional).</summary>
        public Estilo Con(Retoque r, bool encima)
        {
            if (_con == null)
                _con = new Dictionary<Tuple<Retoque, bool>, Estilo>();
            var clave = Tuple.Create(r, encima);
            Estilo e;
            if (_con.TryGetValue(clave, out e))
                return e;
            e = (Estilo)MemberwiseClone();
            e._con = null;
            if (r.Fondo != null && (encima || Fondo == null))
                e.Fondo = r.Fondo;
            e.Bordes = encima ? r.Bordes.Sobre(Bordes) : Bordes.Sobre(r.Bordes);
            Fuente f = Fuente.Copia();
            if (r.Tinta != null && (encima || f.Tinta == null || f.Tinta == Colors.Black)) f.Tinta = r.Tinta;
            if (encima) f.Negrita = r.Negrita ?? f.Negrita; else f.Negrita |= r.Negrita ?? false;
            f.Cursiva = r.Cursiva ?? f.Cursiva;
            f.Tachada = r.Tachada ?? f.Tachada;
            if (r.Subrayado && f.Subrayado == 0) f.Subrayado = 1;
            e.Fuente = f;
            _con[clave] = e;
            return e;
        }
    }

    /// <summary>xl/styles.xml.</summary>
    internal sealed class Estilos
    {
        public readonly Paleta Paleta = new Paleta();
        public Estilo[] Celdas = { new Estilo() };
        public Retoque[] Retoques = { };
        private string[] _codigos = { };

        /// <summary>El código del formato de número de un estilo.</summary>
        public string Codigo(int n)
        {
            return n >= 0 && n < _codigos.Length ? _codigos[n] : "General";
        }

        public Estilo this[int n]
        {
            get { return Celdas[n >= 0 && n < Celdas.Length ? n : 0]; }
        }

        public void Leer(XDocument tema, XDocument x)
        {
            Paleta.LeerTema(tema);
            if (x == null || x.Root == null)
                return;
            XElement r = x.Root;
            Paleta.LeerIndexados(r.Hijo("colors"));
            var formatos = new Dictionary<int, string>();
            foreach (XElement e in r.Hijo("numFmts").Hijos("numFmt"))
                formatos[(int)e.Num("numFmtId", 0)] = e.Atr("formatCode") ?? "General";
            Fuente[] fuentes = r.Hijo("fonts").Hijos("font").Select(e => Fuente.Leer(e, Paleta, null)).ToArray();
            Brush[] fondos = r.Hijo("fills").Hijos("fill").Select(e => Fondo(e, false)).ToArray();
            Bordes[] bordes = r.Hijo("borders").Hijos("border").Select(e => Bordes.Leer(e, Paleta)).ToArray();
            var defecto = new Fuente();
            var codigos = new List<string>();

            Estilo[] celdas = r.Hijo("cellXfs").Hijos("xf").Select(e =>
            {
                int id = (int)e.Num("numFmtId", 0);
                string codigo;
                if (!formatos.TryGetValue(id, out codigo))
                    codigo = Formato.DeFabrica(id);
                codigos.Add(codigo);
                XElement a = e.Hijo("alignment");
                return new Estilo
                {
                    Fuente = Coger(fuentes, (int)e.Num("fontId", 0)) ?? defecto,
                    Fondo = Coger(fondos, (int)e.Num("fillId", 0)),
                    Bordes = Coger(bordes, (int)e.Num("borderId", 0)) ?? Bordes.Ninguno,
                    Formato = Formato.De(codigo),
                    Horizontal = LadoDe(a.Atr("horizontal")),
                    Vertical = a.Atr("vertical") == "top" || a.Atr("vertical") == "justify" ? 0 : a.Atr("vertical") == "center" || a.Atr("vertical") == "distributed" ? 1 : 2,
                    Ajustar = a.Si("wrapText", false) || a.Atr("horizontal") == "justify" || a.Atr("vertical") == "justify",
                    Encoger = a.Si("shrinkToFit", false),
                    Sangria = (int)a.Num("indent", 0),
                    Giro = (int)a.Num("textRotation", 0)
                };
            }).ToArray();
            if (celdas.Length > 0)
                Celdas = celdas;
            _codigos = codigos.ToArray();

            Retoques = r.Hijo("dxfs").Hijos("dxf").Select(e =>
            {
                XElement f = e.Hijo("font");
                return new Retoque
                {
                    Fondo = Fondo(e.Hijo("fill"), true),
                    Tinta = Paleta.Leer(f.Hijo("color")),
                    Negrita = f.Marca("b"),
                    Cursiva = f.Marca("i"),
                    Tachada = f.Marca("strike"),
                    Subrayado = f.Hijo("u") != null,
                    Bordes = Bordes.Leer(e.Hijo("border"), Paleta)
                };
            }).ToArray();
        }

        private static T Coger<T>(T[] v, int n) where T : class
        {
            return n >= 0 && n < v.Length ? v[n] : null;
        }

        private static Lado LadoDe(string s)
        {
            switch (s)
            {
                case "left":
                case "justify": return Lado.Izquierda;
                case "center": return Lado.Centro;
                case "right": return Lado.Derecha;
                case "fill": return Lado.Relleno;
                case "centerContinuous": return Lado.CentroSeleccion;
                case "distributed": return Lado.Distribuido;
                default: return Lado.General;
            }
        }

        private Brush Fondo(XElement e, bool retoque)
        {
            XElement p = e.Hijo("patternFill"), g = e.Hijo("gradientFill");
            Brush b = null;
            if (g != null)
            {
                var paradas = new GradientStopCollection(g.Hijos("stop").Select(s =>
                    new GradientStop(Paleta.Leer(s.Hijo("color")) ?? Colors.White, s.Num("position", 0))));
                b = new LinearGradientBrush(paradas, g.Atr("type") == "path" ? 45 : g.Num("degree", 0));
            }
            else if (p != null)
            {
                string t = p.Atr("patternType");
                Color? delante = Paleta.Leer(p.Hijo("fgColor")), detras = Paleta.Leer(p.Hijo("bgColor"));
                // En los formatos condicionales el color liso va en bgColor.
                if (retoque && (t == null || t == "solid"))
                    delante = detras ?? delante;
                else if (t == null || t == "none")
                    return null;
                if (t == null || t == "solid")
                {
                    if (delante == null && retoque)
                        return null;
                    b = new SolidColorBrush(delante ?? Colors.White);
                }
                else // las tramas, por su color medio
                    b = new SolidColorBrush(Paleta.Mezclar(detras ?? Colors.White, delante ?? Colors.Black, Densidad(t)));
            }
            if (b != null)
                b.Freeze();
            return b;
        }

        private static double Densidad(string t)
        {
            switch (t)
            {
                case "gray0625": return 0.0625;
                case "gray125": return 0.125;
                case "lightGray": return 0.25;
                case "darkGray": return 0.75;
                case "mediumGray": return 0.5;
                default: return t.StartsWith("dark", StringComparison.Ordinal) ? 0.5 : 0.25;
            }
        }
    }
}
