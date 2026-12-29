using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace QuickLook.Plugin.OfficeFluido
{
    internal enum Tipo : byte { Vacia, Numero, Compartido, Suelto, Logico, Error }

    internal struct Celda
    {
        public ushort Col; // desde 1
        public ushort Estilo;
        public Tipo Tipo;
        /// <summary>El número, o el índice del texto.</summary>
        public double Valor;
    }

    /// <summary>Una fórmula que el fichero solo guarda en la primera celda de su grupo.</summary>
    internal sealed class FormulaCompartida
    {
        public string Texto;
        public int Fila, Col;
    }

    internal sealed class Fila
    {
        public int N; // desde 1
        /// <summary>En píxeles al 100 %; -1 si el fichero no lo dice.</summary>
        public double Alto = -1;
        public bool Oculta;
        public int Estilo = -1;
        public Celda[] Celdas;
        /// <summary>En paralelo a Celdas (string o FormulaCompartida); null si no hay ninguna.</summary>
        public object[] Formulas;
        /// <summary>Posición de su borde de arriba; la pone la cuadrícula.</summary>
        public double Arriba;

        public int Buscar(int col)
        {
            int a = 0, b = Celdas.Length - 1;
            while (a <= b)
            {
                int m = (a + b) >> 1, c = Celdas[m].Col;
                if (c == col) return m;
                if (c < col) a = m + 1; else b = m - 1;
            }
            return ~a;
        }
    }

    /// <summary>Texto con trozos de distinta letra.</summary>
    internal sealed class Rico
    {
        public struct Trozo { public int Ini, Largo; public Fuente Fuente; }
        public string Texto;
        public List<Trozo> Trozos = new List<Trozo>();
        public override string ToString() { return Texto; }
    }

    internal struct Rango
    {
        public int F1, C1, F2, C2;

        public bool Tiene(int f, int c) { return f >= F1 && f <= F2 && c >= C1 && c <= C2; }

        public static Rango? Leer(string s)
        {
            if (string.IsNullOrEmpty(s))
                return null;
            string[] p = s.Replace("$", "").Split(':');
            var r = new Rango();
            Ref(p[0], out r.F1, out r.C1);
            if (p.Length > 1) Ref(p[1], out r.F2, out r.C2);
            else { r.F2 = r.F1; r.C2 = r.C1; }
            if (r.C1 == 0) r.C1 = 1;
            if (r.F1 == 0) r.F1 = 1;
            if (r.C2 == 0) r.C2 = Hoja.MaxCol;
            if (r.F2 == 0) r.F2 = Hoja.MaxFila;
            return r;
        }

        public static void Ref(string s, out int fila, out int col)
        {
            fila = col = 0;
            foreach (char x in s)
            {
                if (x >= '0' && x <= '9') fila = fila * 10 + x - '0';
                else if (x >= 'A' && x <= 'Z') col = col * 26 + x - 'A' + 1;
                else if (x >= 'a' && x <= 'z') col = col * 26 + x - 'a' + 1;
            }
        }

        public static string Letras(int c)
        {
            string s = "";
            for (; c > 0; c = (c - 1) / 26)
                s = (char)('A' + (c - 1) % 26) + s;
            return s;
        }
    }

    internal sealed class Dibujo
    {
        public int C1, F1, C2, F2; // desde 0; C2 = -1 si va por tamaño
        public double DC1, DF1, DC2, DF2, Ancho, Alto;
        public ImageSource Imagen;
        public Grafico Grafico;
        public string Texto;
        public bool EsGrafico, Centrado;
        /// <summary>Dentro de un grupo: la parte de su ancla que ocupa (0 a 1).</summary>
        public double GX, GY, GAncho = 1, GAlto = 1;
        /// <summary>0 = rectángulo, 1 = elipse, 2 = rectángulo redondeado, 3 = línea.</summary>
        public int Figura;
        public bool VolteadoH, VolteadoV;
        /// <summary>El texto de la forma: 0 = arriba, 1 = centro, 2 = abajo.</summary>
        public int Vertical;
        public Brush Fondo;
        public Color? Linea, Tinta;

        public Dibujo Copia()
        {
            return (Dibujo)MemberwiseClone();
        }
    }

    internal sealed class Tabla
    {
        public Rango R;
        public int Cabeceras = 1, Totales;
        public bool Bandas, BandasCol, PrimeraCol, UltimaCol, Filtro;
        public Retoque Todo, Cabecera, Total, Banda1, Banda2, Primera, Ultima;
    }

    /// <summary>Un minigráfico: una serie dibujada dentro de una celda.</summary>
    internal sealed class Mini
    {
        /// <summary>0 = líneas, 1 = columnas, 2 = ganancias y pérdidas.</summary>
        public int Clase;
        public Color Tinta, Negativo;
        public bool MarcaNegativos, Marcas;
        public Rango Datos;
        public double?[] Valores;
    }

    internal struct Col
    {
        public int De, A;
        public double Ancho;
        public int Estilo;
        public bool Oculta;
    }

    /// <summary>Una hoja. La lee un hilo, que va dejando lotes de filas; la cuadrícula los recoge.</summary>
    internal sealed class Hoja
    {
        public const int MaxFila = 1048576, MaxCol = 16384;

        public string Nombre, Parte;
        public Color? Pestana;

        // La cabecera está puesta antes del primer lote.
        public double AltoDefecto = 20, AnchoDefecto = 64, Zoom = 1;
        public bool Lineas = true, Ceros = true, FilasOcultas, VerFormulas;
        public int FijasF, FijasC;
        public readonly List<Col> Cols = new List<Col>();

        // Y esto, cuando Completa.
        public List<Rango> Unidas = new List<Rango>();
        public List<Regla> Reglas = new List<Regla>();
        public List<Tabla> Tablas = new List<Tabla>();
        public List<Dibujo> Dibujos = new List<Dibujo>();
        /// <summary>Por celda: fila * 32768 + columna.</summary>
        public Dictionary<long, Mini> Minis = new Dictionary<long, Mini>();
        public Rango? Filtro;

        private readonly Queue<List<Fila>> _lotes = new Queue<List<Fila>>();
        private Action _novedad;
        private bool _hayNovedad;
        public bool Pedida;
        /// <summary>Se puede enseñar: hay filas de sobra para la primera pantalla, o ya está entera.</summary>
        public readonly ManualResetEventSlim Lista = new ManualResetEventSlim();
        public volatile bool Completa, Fallida;

        internal void Publicar(List<Fila> lote, bool completa)
        {
            Action a;
            lock (_lotes)
            {
                if (lote.Count > 0) _lotes.Enqueue(lote);
                if (completa) Completa = true;
                _hayNovedad = true;
                a = _novedad;
            }
            if (a != null) a();
        }

        /// <summary>«aviso» puede llegar desde cualquier hilo.</summary>
        public void Seguir(Action aviso)
        {
            bool ya;
            lock (_lotes)
            {
                _novedad = aviso;
                ya = _hayNovedad;
            }
            if (ya && aviso != null) aviso();
        }

        public List<List<Fila>> Recoger(out bool completa)
        {
            lock (_lotes)
            {
                var l = _lotes.ToList();
                _lotes.Clear();
                completa = Completa;
                return l;
            }
        }
    }

    /// <summary>Un .xlsx abierto. Solo se lee: enseña los resultados que dejó Excel, sin calcular nada.</summary>
    internal sealed class Libro
    {
        private readonly byte[] _zip;
        private readonly Dictionary<string, string> _nombres = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private volatile bool _cancelado;

        public readonly List<Hoja> Hojas = new List<Hoja>();
        public readonly Estilos Estilos = new Estilos();
        public int Activa;
        public bool Desde1904;
        /// <summary>Ancho en píxeles de la cifra más ancha de la letra normal: la unidad de las columnas.</summary>
        public double Cifra = 7;

        // Un solo hilo escribe cada lista y publica después la cuenta.
        private object[] _compartidos = new object[0];
        private volatile int _nCompartidos;
        private readonly ManualResetEventSlim _finCompartidos = new ManualResetEventSlim();
        private readonly List<object> _sueltos = new List<object>();
        private XDocument _estilosXml;

        /// <summary>Lo bastante pequeño para leer de antemano todas sus hojas.</summary>
        public bool Ligero { get { return _zip.Length < 20 << 20; } }

        private Libro(byte[] zip)
        {
            _zip = zip;
        }

        /// <summary>Lee lo común y empieza con la hoja activa. Lanza una excepción si no es un .xlsx.</summary>
        public static Libro Abrir(string ruta)
        {
            byte[] datos;
            // Entero en memoria: el fichero queda libre, y se puede leer aunque Excel lo tenga abierto.
            using (var f = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                datos = new byte[f.Length];
                int n = 0, k;
                while (n < datos.Length && (k = f.Read(datos, n, datos.Length - n)) > 0) n += k;
            }
            var l = new Libro(datos);
            l.LeerComun();
            l.Pedir(l.Hojas[l.Activa]);
            return l;
        }

        public void Cerrar()
        {
            _cancelado = true;
            foreach (Hoja h in Hojas) h.Seguir(null);
        }

        public object Texto(Celda c)
        {
            int n = (int)c.Valor;
            if (c.Tipo == Tipo.Compartido)
                return n >= 0 && n < _nCompartidos ? _compartidos[n] : "";
            lock (_sueltos)
                return n >= 0 && n < _sueltos.Count ? _sueltos[n] : "";
        }

        private ZipArchive Zip()
        {
            return new ZipArchive(new MemoryStream(_zip, false), ZipArchiveMode.Read);
        }

        private Stream Abrir(ZipArchive z, string parte)
        {
            string real;
            ZipArchiveEntry e = parte != null && _nombres.TryGetValue(parte, out real) ? z.GetEntry(real) : null;
            return e == null ? null : new BufferedStream(e.Open(), 1 << 16);
        }

        private XDocument Doc(ZipArchive z, string parte)
        {
            using (Stream s = Abrir(z, parte))
            {
                if (s == null) return null;
                using (XmlReader r = XmlReader.Create(s, Ajustes(false)))
                    return XDocument.Load(r, LoadOptions.PreserveWhitespace);
            }
        }

        private static XmlReaderSettings Ajustes(bool sinBlancos)
        {
            return new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                CheckCharacters = false,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = sinBlancos
            };
        }

        private struct Relacion { public string Id, Tipo, Destino; }

        private List<Relacion> Relaciones(ZipArchive z, string parte)
        {
            int b = parte.LastIndexOf('/');
            string carpeta = b < 0 ? "" : parte.Substring(0, b);
            XDocument x = Doc(z, (carpeta.Length > 0 ? carpeta + "/" : "") + "_rels/" + parte.Substring(b + 1) + ".rels");
            var l = new List<Relacion>();
            if (x == null)
                return l;
            foreach (XElement e in x.Root.Hijos("Relationship"))
            {
                string d = e.Atr("Target") ?? "", t = e.Atr("Type") ?? "";
                if (e.Atr("TargetMode") != "External")
                {
                    var trozos = d.StartsWith("/", StringComparison.Ordinal) ? new List<string>() : carpeta.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                    foreach (string t2 in Uri.UnescapeDataString(d).Split('/'))
                    {
                        if (t2 == ".." && trozos.Count > 0) trozos.RemoveAt(trozos.Count - 1);
                        else if (t2.Length > 0 && t2 != "." && t2 != "..") trozos.Add(t2);
                    }
                    d = string.Join("/", trozos);
                }
                l.Add(new Relacion { Id = e.Atr("Id"), Tipo = t.Substring(t.LastIndexOf('/') + 1), Destino = d });
            }
            return l;
        }

        private static string Destino(List<Relacion> l, string tipo)
        {
            return l.Where(r => r.Tipo == tipo).Select(r => r.Destino).FirstOrDefault();
        }

        private void LeerComun()
        {
            using (ZipArchive z = Zip())
            {
                foreach (ZipArchiveEntry e in z.Entries)
                    _nombres[e.FullName.Replace('\\', '/').TrimStart('/')] = e.FullName;
                string libro = Destino(Relaciones(z, ""), "officeDocument") ?? "xl/workbook.xml";
                XDocument x = Doc(z, libro);
                if (x == null)
                    throw new InvalidDataException("No es un libro de Excel");
                List<Relacion> rel = Relaciones(z, libro);

                string cadenas = Destino(rel, "sharedStrings");
                _estilosXml = Doc(z, Destino(rel, "styles"));
                Estilos.Leer(Doc(z, Destino(rel, "theme")), _estilosXml);
                Documento.Hilo("textos", ThreadPriority.Normal, () => LeerCompartidos(cadenas));

                Fuente normal = _estilosXml == null ? new Fuente()
                    : Fuente.Leer(_estilosXml.Root.Hijo("fonts").Hijo("font"), Estilos.Paleta, null);
                Cifra = MedirCifra(normal);

                Desde1904 = x.Root.Hijo("workbookPr").Si("date1904", false);
                int activa = (int)x.Root.Hijo("bookViews").Hijo("workbookView").Num("activeTab", 0), n = 0;
                foreach (XElement e in x.Root.Hijo("sheets").Hijos("sheet"))
                {
                    string id = e.Attributes().Where(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0).Select(a => a.Value).FirstOrDefault();
                    string estado = e.Atr("state");
                    Relacion r = rel.FirstOrDefault(q => q.Id == id);
                    if ((estado == null || estado == "visible") && r.Destino != null)
                    {
                        if (n <= activa) Activa = Hojas.Count;
                        Hojas.Add(new Hoja { Nombre = e.Atr("name") ?? "", Parte = r.Destino });
                    }
                    n++;
                }
                if (Hojas.Count == 0)
                    throw new InvalidDataException("El libro no tiene hojas");
            }
        }

        private static double MedirCifra(Fuente f)
        {
            double m = 0;
            for (char c = '0'; c <= '9'; c++)
                m = Math.Max(m, new FormattedText(c.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, f.Tipo, f.Em(1),
                    Brushes.Black, null, TextFormattingMode.Display, 1).WidthIncludingTrailingWhitespace);
            return Math.Max(1, Math.Round(m));
        }

        // ------------------------------------------------------------ textos compartidos

        private void LeerCompartidos(string parte)
        {
            try
            {
                using (ZipArchive z = Zip())
                using (Stream s = Abrir(z, parte))
                {
                    if (s == null) return;
                    using (XmlReader r = XmlReader.Create(s, Ajustes(false)))
                    {
                        var v = new object[1024];
                        int n = 0;
                        while (!_cancelado && r.Read())
                        {
                            if (r.NodeType != XmlNodeType.Element || r.LocalName != "si") continue;
                            if (n == v.Length) Array.Resize(ref v, n * 2);
                            v[n++] = LeerTexto(r);
                            _compartidos = v;
                            _nCompartidos = n;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Se enseñan los textos leídos hasta aquí.
            }
            finally
            {
                _finCompartidos.Set();
            }
        }

        /// <summary>Un &lt;si&gt; o &lt;is&gt;: texto corrido o por trozos. Deja el lector en su cierre.</summary>
        private object LeerTexto(XmlReader r)
        {
            if (r.IsEmptyElement)
                return "";
            string fin = r.LocalName, solo = null;
            StringBuilder b = null;
            Rico rico = null;
            Fuente fuente = null;
            int fondo = r.Depth;
            bool leido = r.Read();
            while (leido && !(r.NodeType == XmlNodeType.EndElement && r.Depth == fondo))
            {
                if (r.NodeType == XmlNodeType.Element)
                {
                    if (r.LocalName == "rPh" || r.LocalName == "phoneticPr")
                    {
                        r.Skip();
                        leido = !r.EOF;
                        continue;
                    }
                    if (r.LocalName == "r")
                        fuente = null;
                    else if (r.LocalName == "rPr")
                    {
                        fuente = Fuente.Leer((XElement)XNode.ReadFrom(r), Estilos.Paleta, null);
                        leido = !r.EOF;
                        continue;
                    }
                    else if (r.LocalName == "t")
                    {
                        string t = Contenido(r);
                        if (solo == null && fuente == null) solo = t;
                        else
                        {
                            if (b == null) b = new StringBuilder(solo ?? "");
                            if (fuente != null)
                            {
                                if (rico == null) rico = new Rico();
                                rico.Trozos.Add(new Rico.Trozo { Ini = b.Length, Largo = t.Length, Fuente = fuente });
                            }
                            b.Append(t);
                            solo = "";
                        }
                    }
                }
                leido = r.Read();
            }
            string texto = b != null ? b.ToString() : solo ?? "";
            if (rico == null)
                return texto;
            rico.Texto = texto;
            return rico;
        }

        /// <summary>El texto de un elemento sencillo; deja el lector en su cierre.</summary>
        private static string Contenido(XmlReader r)
        {
            if (r.IsEmptyElement)
                return "";
            string s = "";
            while (r.Read() && r.NodeType != XmlNodeType.EndElement)
                if (r.NodeType == XmlNodeType.Text || r.NodeType == XmlNodeType.CDATA || r.NodeType == XmlNodeType.SignificantWhitespace || r.NodeType == XmlNodeType.Whitespace)
                    s = s.Length == 0 ? r.Value : s + r.Value;
            if (s.IndexOf("_x", StringComparison.Ordinal) >= 0)
                s = Regex.Replace(s, "_x([0-9A-Fa-f]{4})_", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
            return s.IndexOf('\r') >= 0 ? s.Replace("\r\n", "\n").Replace("\r", "") : s;
        }

        private int Suelto(object t)
        {
            lock (_sueltos)
            {
                _sueltos.Add(t);
                return _sueltos.Count - 1;
            }
        }

        // ------------------------------------------------------------ hojas

        /// <summary>Empieza a leer la hoja si aún no se había pedido.</summary>
        public void Pedir(Hoja h)
        {
            if (h.Pedida)
                return;
            h.Pedida = true;
            Documento.Hilo("hoja", ThreadPriority.Normal, () => LeerHoja(h));
        }

        private const int PrimerLote = 200, Lote = 4000;
        /// <summary>Si la hoja acaba antes de esto, se enseña de una vez, con sus celdas unidas y todo.</summary>
        private const int Paciencia = 250;

        private void LeerHoja(Hoja h)
        {
            var reloj = Stopwatch.StartNew();
            var pendientes = new List<Fila>();
            var todas = new List<Fila>();
            try
            {
                using (ZipArchive z = Zip())
                using (Stream s = Abrir(z, h.Parte))
                {
                    if (s == null) throw new InvalidDataException("Falta " + h.Parte);
                    using (XmlReader r = XmlReader.Create(s, Ajustes(true)))
                    {
                        var compartidas = new Dictionary<string, FormulaCompartida>();
                        var celdas = new List<Celda>();
                        string dibujo = null;
                        int fila = 0, maxTexto = -1;
                        bool sigue = r.Read();
                        while (sigue && !_cancelado)
                        {
                            if (r.NodeType != XmlNodeType.Element)
                            {
                                sigue = r.Read();
                                continue;
                            }
                            switch (r.LocalName)
                            {
                                case "row":
                                    Fila f = LeerFila(r, ref fila, celdas, compartidas, ref maxTexto);
                                    pendientes.Add(f);
                                    todas.Add(f);
                                    if (pendientes.Count >= (todas.Count <= PrimerLote ? PrimerLote : Lote))
                                    {
                                        EsperarTextos(maxTexto);
                                        h.Publicar(pendientes, false);
                                        pendientes = new List<Fila>();
                                    }
                                    if (todas.Count >= PrimerLote && !h.Lista.IsSet && reloj.ElapsedMilliseconds > Paciencia)
                                        h.Lista.Set();
                                    break;
                                case "worksheet":
                                case "sheetData":
                                case "sheetPr":
                                case "sheetViews":
                                    break;
                                case "tabColor":
                                    h.Pestana = Estilos.Paleta.Leer((XElement)XNode.ReadFrom(r));
                                    continue;
                                case "sheetView":
                                    Vista(h, (XElement)XNode.ReadFrom(r));
                                    continue;
                                case "sheetFormatPr":
                                    Medidas(h, (XElement)XNode.ReadFrom(r));
                                    continue;
                                case "cols":
                                    Columnas(h, (XElement)XNode.ReadFrom(r));
                                    continue;
                                case "mergeCells":
                                    foreach (XElement e in ((XElement)XNode.ReadFrom(r)).Hijos("mergeCell"))
                                    {
                                        Rango? u = Rango.Leer(e.Atr("ref"));
                                        if (u != null) h.Unidas.Add(u.Value);
                                    }
                                    continue;
                                case "conditionalFormatting":
                                    Regla.Leer((XElement)XNode.ReadFrom(r), Estilos, h.Reglas);
                                    continue;
                                case "autoFilter":
                                    h.Filtro = Rango.Leer(((XElement)XNode.ReadFrom(r)).Atr("ref"));
                                    continue;
                                case "extLst":
                                    var extras = (XElement)XNode.ReadFrom(r);
                                    Intentar(() => LeerMinis(h, extras));
                                    continue;
                                case "drawing":
                                    dibujo = ((XElement)XNode.ReadFrom(r)).Atr("id");
                                    continue;
                                default:
                                    r.Skip();
                                    sigue = !r.EOF;
                                    continue;
                            }
                            sigue = r.Read();
                        }
                        if (_cancelado) return;
                        List<Relacion> rel = Relaciones(z, h.Parte);
                        Intentar(() => LeerTablas(z, h, rel));
                        Intentar(() => LeerDibujos(z, h, rel.Where(q => q.Id == dibujo && dibujo != null).Select(q => q.Destino).FirstOrDefault(), todas));
                        EsperarTextos(maxTexto);
                        Intentar(() => LlenarMinis(h, todas));
                        h.Reglas = h.Reglas.OrderBy(q => q.Prioridad).ToList();
                        foreach (Regla q in h.Reglas) Intentar(() => q.Preparar(this, todas));
                    }
                }
            }
            catch (Exception)
            {
                h.Fallida = todas.Count == 0; // si había filas, se enseñan las leídas
            }
            finally
            {
                h.Publicar(pendientes, true);
                h.Lista.Set();
            }
        }

        private static void Intentar(Action a)
        {
            try { a(); }
            catch (Exception) { } // un adorno ilegible no quita la hoja
        }

        private void EsperarTextos(int max)
        {
            while (max >= _nCompartidos && !_finCompartidos.IsSet && !_cancelado)
                _finCompartidos.Wait(2);
        }

        private Fila LeerFila(XmlReader r, ref int fila, List<Celda> celdas, Dictionary<string, FormulaCompartida> compartidas, ref int maxTexto)
        {
            var f = new Fila();
            bool vacia = r.IsEmptyElement, conEstilo = false;
            fila++;
            while (r.MoveToNextAttribute())
                switch (r.LocalName)
                {
                    case "r": fila = Entero(r.Value); break;
                    case "ht": f.Alto = Math.Round(Doble(r.Value) * 96 / 72); break;
                    case "hidden": f.Oculta = Cierto(r.Value); break;
                    case "s": f.Estilo = Entero(r.Value); break;
                    case "customFormat": conEstilo = Cierto(r.Value); break;
                }
            r.MoveToElement();
            f.N = fila;
            if (!conEstilo) f.Estilo = -1;
            celdas.Clear();
            List<object> formulas = null;
            if (!vacia)
            {
                int col = 0, fondo = r.Depth;
                bool desorden = false;
                while (r.Read() && !(r.NodeType == XmlNodeType.EndElement && r.Depth == fondo))
                {
                    if (r.NodeType != XmlNodeType.Element || r.LocalName != "c") continue;
                    var c = new Celda();
                    string tipo = null, valor = null;
                    object formula = null, texto = null;
                    bool sola = r.IsEmptyElement;
                    int antes = col++;
                    while (r.MoveToNextAttribute())
                    {
                        string a = r.LocalName;
                        if (a == "r")
                        {
                            int nada;
                            Rango.Ref(r.Value, out nada, out col);
                        }
                        else if (a == "s") c.Estilo = (ushort)Entero(r.Value);
                        else if (a == "t") tipo = r.Value;
                    }
                    r.MoveToElement();
                    if (col <= antes) desorden = true;
                    c.Col = (ushort)Math.Min(Hoja.MaxCol, Math.Max(1, col));
                    if (!sola)
                    {
                        int dentro = r.Depth;
                        while (r.Read() && !(r.NodeType == XmlNodeType.EndElement && r.Depth == dentro))
                        {
                            if (r.NodeType != XmlNodeType.Element) continue;
                            if (r.LocalName == "v") valor = Contenido(r);
                            else if (r.LocalName == "is") texto = LeerTexto(r);
                            else if (r.LocalName == "f") formula = LeerFormula(r, fila, col, compartidas);
                        }
                    }
                    if (texto != null)
                    {
                        c.Tipo = Tipo.Suelto;
                        c.Valor = Suelto(texto);
                    }
                    else if (valor != null && (valor.Length > 0 || tipo == "str"))
                        switch (tipo)
                        {
                            case "s":
                                c.Tipo = Tipo.Compartido;
                                c.Valor = Entero(valor);
                                if (c.Valor > maxTexto) maxTexto = (int)c.Valor;
                                break;
                            case "str": c.Tipo = Tipo.Suelto; c.Valor = Suelto(valor); break;
                            case "b": c.Tipo = Tipo.Logico; c.Valor = Cierto(valor) ? 1 : 0; break;
                            case "e": c.Tipo = Tipo.Error; c.Valor = Suelto(valor); break;
                            case "d":
                                DateTime d;
                                if (DateTime.TryParse(valor, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d))
                                {
                                    c.Tipo = Tipo.Numero;
                                    c.Valor = d.ToOADate() - (Desde1904 ? 1462 : 0);
                                }
                                else { c.Tipo = Tipo.Suelto; c.Valor = Suelto(valor); }
                                break;
                            default: c.Tipo = Tipo.Numero; c.Valor = Doble(valor); break;
                        }
                    if (formula != null && formulas == null)
                        formulas = new List<object>(Enumerable.Repeat<object>(null, celdas.Count));
                    if (formulas != null) formulas.Add(formula);
                    celdas.Add(c);
                }
                if (desorden)
                {
                    int[] orden = Enumerable.Range(0, celdas.Count).OrderBy(i => celdas[i].Col).ToArray();
                    f.Celdas = orden.Select(i => celdas[i]).ToArray();
                    if (formulas != null) f.Formulas = orden.Select(i => formulas[i]).ToArray();
                    return f;
                }
            }
            f.Celdas = celdas.ToArray();
            if (formulas != null) f.Formulas = formulas.ToArray();
            return f;
        }

        private static object LeerFormula(XmlReader r, int fila, int col, Dictionary<string, FormulaCompartida> compartidas)
        {
            bool compartida = r.GetAttribute("t") == "shared";
            string si = r.GetAttribute("si"), t = Contenido(r);
            if (!compartida || si == null)
                return t.Length > 0 ? t : null;
            FormulaCompartida c;
            if (t.Length > 0)
                compartidas[si] = c = new FormulaCompartida { Texto = t, Fila = fila, Col = col };
            else
                compartidas.TryGetValue(si, out c);
            return c;
        }

        private static int Entero(string s)
        {
            int v = 0;
            foreach (char c in s)
            {
                if (c < '0' || c > '9') break;
                v = v * 10 + c - '0';
            }
            return v;
        }

        private static double Doble(string s)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        private static bool Cierto(string s)
        {
            return s == "1" || s == "true";
        }

        private static void Vista(Hoja h, XElement v)
        {
            h.Lineas = v.Si("showGridLines", true);
            h.Ceros = v.Si("showZeros", true);
            h.VerFormulas = v.Si("showFormulas", false);
            h.Zoom = Math.Max(0.4, Math.Min(2, v.Num("zoomScale", 100) / 100));
            XElement p = v.Hijo("pane");
            string estado = p.Atr("state");
            if (estado == "frozen" || estado == "frozenSplit")
            {
                h.FijasF = (int)p.Num("ySplit", 0);
                h.FijasC = (int)p.Num("xSplit", 0);
            }
        }

        private double Pixeles(double ancho)
        {
            return Math.Truncate((256 * ancho + Math.Truncate(128 / Cifra)) / 256 * Cifra);
        }

        private void Medidas(Hoja h, XElement e)
        {
            h.AltoDefecto = Math.Max(1, Math.Round(e.Num("defaultRowHeight", 15) * 96 / 72));
            h.FilasOcultas = e.Si("zeroHeight", false);
            double base8 = e.Num("baseColWidth", 8) * Cifra + 2 * Math.Ceiling(Cifra / 4) + 1;
            h.AnchoDefecto = e.Attribute("defaultColWidth") != null ? Pixeles(e.Num("defaultColWidth", 9)) : Math.Ceiling(base8 / 8) * 8;
        }

        private void Columnas(Hoja h, XElement e)
        {
            foreach (XElement c in e.Hijos("col"))
                h.Cols.Add(new Col
                {
                    De = Math.Max(1, (int)c.Num("min", 1)),
                    A = Math.Min(Hoja.MaxCol, (int)c.Num("max", 1)),
                    Ancho = c.Attribute("width") == null ? h.AnchoDefecto : Pixeles(c.Num("width", 9)),
                    Estilo = (int)c.Num("style", -1),
                    Oculta = c.Si("hidden", false)
                });
        }

        // ------------------------------------------------------------ tablas

        private void LeerTablas(ZipArchive z, Hoja h, List<Relacion> rel)
        {
            foreach (Relacion r in rel)
            {
                if (r.Tipo != "table" && r.Tipo != "pivotTable") continue;
                XDocument x = Doc(z, r.Destino);
                if (x == null) continue;
                XElement e = x.Root;
                bool dinamica = r.Tipo == "pivotTable";
                Rango? donde = Rango.Leer(dinamica ? e.Hijo("location").Atr("ref") : e.Atr("ref"));
                if (donde == null) continue;
                XElement i = e.Hijo(dinamica ? "pivotTableStyleInfo" : "tableStyleInfo");
                var t = new Tabla
                {
                    R = donde.Value,
                    Cabeceras = dinamica ? Math.Max(1, (int)e.Hijo("location").Num("firstDataRow", 1)) : (int)e.Num("headerRowCount", 1),
                    Totales = dinamica ? (e.Si("rowGrandTotals", true) ? 1 : 0) : (int)e.Num("totalsRowCount", 0),
                    Bandas = i.Si("showRowStripes", false),
                    BandasCol = i.Si("showColumnStripes", false) || i.Si("showColStripes", false),
                    PrimeraCol = !dinamica && i.Si("showFirstColumn", false),
                    UltimaCol = !dinamica && i.Si("showLastColumn", false),
                    Filtro = !dinamica && e.Hijo("autoFilter") != null
                };
                VestirTabla(t, i.Atr("name"), dinamica);
                h.Tablas.Add(t);
            }
        }

        private void VestirTabla(Tabla t, string nombre, bool dinamica)
        {
            if (string.IsNullOrEmpty(nombre))
                return;
            XElement propio = _estilosXml == null ? null : _estilosXml.Root.Hijo("tableStyles").Hijos("tableStyle").FirstOrDefault(e => e.Atr("name") == nombre);
            if (propio != null)
            {
                foreach (XElement e in propio.Hijos("tableStyleElement"))
                {
                    int n = (int)e.Num("dxfId", -1);
                    if (n < 0 || n >= Estilos.Retoques.Length) continue;
                    Retoque q = Estilos.Retoques[n];
                    switch (e.Atr("type"))
                    {
                        case "wholeTable": t.Todo = q; break;
                        case "headerRow": t.Cabecera = q; break;
                        case "totalRow": t.Total = q; break;
                        case "firstRowStripe": t.Banda1 = q; break;
                        case "secondRowStripe": t.Banda2 = q; break;
                        case "firstColumn": t.Primera = q; break;
                        case "lastColumn": t.Ultima = q; break;
                    }
                }
                return;
            }

            // Los de fábrica no vienen en el fichero: van por familias de siete (negro y los seis énfasis).
            Match m = Regex.Match(nombre, "(Light|Medium|Dark)(\\d+)$");
            if (!m.Success)
                return;
            int num = int.Parse(m.Groups[2].Value), familia = (num - 1) / 7, k = (num - 1) % 7;
            Paleta p = Estilos.Paleta;
            int tema = k == 0 ? 1 : k + 3;
            Color c = p.Tema(tema, 0);
            Color claro = k == 0 ? p.Tema(0, -0.15) : p.Tema(tema, 0.8), medio = k == 0 ? p.Tema(0, -0.35) : p.Tema(tema, 0.6);
            Color raya = k == 0 ? p.Tema(1, 0) : p.Tema(tema, 0.4), blanco = p.Tema(0, 0);
            var fuerte = new Retoque { Negrita = true };
            t.Primera = t.Ultima = fuerte;
            if (dinamica)
            {
                Color fondo = m.Groups[1].Value == "Light" ? claro : c;
                Color? tinta = m.Groups[1].Value == "Light" ? (Color?)null : blanco;
                t.Cabecera = new Retoque { Fondo = Liso(fondo), Negrita = true, Tinta = tinta, Bordes = Horizontales(new Borde(), new Borde(1, raya)) };
                t.Total = new Retoque { Fondo = Liso(claro), Negrita = true, Bordes = Horizontales(new Borde(1, raya), new Borde()) };
                return;
            }
            var fina = new Borde(1, raya);
            switch (m.Groups[1].Value + familia)
            {
                case "Light0":
                    t.Cabecera = new Retoque { Negrita = true, Tinta = k == 0 ? c : p.Tema(tema, -0.25), Bordes = Horizontales(new Borde(1, c), new Borde(1, c)) };
                    t.Todo = new Retoque { Tinta = k == 0 ? c : p.Tema(tema, -0.25) };
                    t.Banda1 = new Retoque { Fondo = Liso(claro) };
                    t.Total = new Retoque { Negrita = true, Bordes = Horizontales(new Borde(1, c), new Borde(1, c)) };
                    break;
                case "Light1":
                    t.Cabecera = new Retoque { Fondo = Liso(c), Tinta = blanco, Negrita = true };
                    t.Todo = new Retoque { Bordes = Horizontales(new Borde(1, c), new Borde(1, c)) };
                    t.Total = new Retoque { Negrita = true, Bordes = Horizontales(new Borde(3, c) { Doble = true }, new Borde(1, c)) };
                    break;
                case "Light2":
                    t.Todo = new Retoque { Bordes = Cuatro(new Borde(1, c)) };
                    t.Cabecera = new Retoque { Negrita = true, Bordes = new Bordes { Aba = new Borde(2, c) } };
                    t.Banda1 = new Retoque { Fondo = Liso(claro) };
                    t.Total = new Retoque { Negrita = true, Bordes = new Bordes { Arr = new Borde(3, c) { Doble = true } } };
                    break;
                case "Medium0":
                    t.Todo = new Retoque { Bordes = Horizontales(fina, fina) };
                    t.Cabecera = new Retoque { Fondo = Liso(c), Tinta = blanco, Negrita = true };
                    t.Banda1 = new Retoque { Fondo = Liso(claro) };
                    t.Total = new Retoque { Negrita = true, Bordes = new Bordes { Arr = new Borde(3, c) { Doble = true } } };
                    break;
                case "Medium1":
                    t.Todo = new Retoque { Fondo = Liso(claro), Bordes = Cuatro(new Borde(1, blanco)) };
                    t.Cabecera = new Retoque { Fondo = Liso(c), Tinta = blanco, Negrita = true, Bordes = new Bordes { Aba = new Borde(3, blanco) } };
                    t.Banda1 = new Retoque { Fondo = Liso(medio) };
                    t.Total = new Retoque { Fondo = Liso(c), Tinta = blanco, Negrita = true, Bordes = new Bordes { Arr = new Borde(3, blanco) } };
                    t.Primera = t.Ultima = new Retoque { Fondo = Liso(c), Tinta = blanco, Negrita = true };
                    break;
                case "Medium2":
                    t.Cabecera = new Retoque { Fondo = Liso(c), Tinta = blanco, Negrita = true, Bordes = Horizontales(new Borde(2, Colors.Black), new Borde(2, Colors.Black)) };
                    t.Banda1 = new Retoque { Fondo = Liso(p.Tema(0, -0.15)) };
                    t.Total = new Retoque { Negrita = true, Bordes = Horizontales(new Borde(3, Colors.Black) { Doble = true }, new Borde(2, Colors.Black)) };
                    break;
                case "Medium3":
                    t.Todo = new Retoque { Fondo = Liso(claro), Bordes = Cuatro(fina) };
                    t.Cabecera = fuerte;
                    t.Banda1 = new Retoque { Fondo = Liso(medio) };
                    t.Total = new Retoque { Negrita = true, Bordes = new Bordes { Arr = new Borde(2, c) } };
                    break;
                default: // Dark
                    bool oscuro = familia == 0;
                    t.Todo = oscuro
                        ? new Retoque { Fondo = Liso(k == 0 ? p.Tema(1, 0.45) : c), Tinta = blanco }
                        : new Retoque { Fondo = Liso(claro) };
                    t.Cabecera = new Retoque { Fondo = Liso(Colors.Black), Tinta = blanco, Negrita = true };
                    t.Banda1 = new Retoque { Fondo = Liso(oscuro ? (k == 0 ? p.Tema(1, 0.25) : p.Tema(tema, -0.25)) : medio) };
                    t.Total = new Retoque { Negrita = true, Bordes = new Bordes { Arr = new Borde(2, blanco) } };
                    break;
            }
        }

        private static Brush Liso(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static Bordes Horizontales(Borde arriba, Borde abajo)
        {
            return new Bordes { Arr = arriba, Aba = abajo };
        }

        private static Bordes Cuatro(Borde b)
        {
            return new Bordes { Arr = b, Aba = b, Izq = b, Der = b };
        }

        // ------------------------------------------------------------ minigráficos

        private void LeerMinis(Hoja h, XElement extras)
        {
            foreach (XElement g in extras.Todos("sparklineGroup"))
            {
                string tipo = g.Atr("type");
                Color tinta = Estilos.Paleta.Leer(g.Hijo("colorSeries")) ?? Color.FromRgb(0x37, 0x60, 0x92);
                Color negativo = Estilos.Paleta.Leer(g.Hijo("colorNegative")) ?? Colors.Red;
                foreach (XElement s in g.Todos("sparkline"))
                {
                    XElement f = s.Hijo("f"), donde = s.Hijo("sqref");
                    if (f == null || donde == null) continue;
                    int k = f.Value.LastIndexOf('!');
                    if (k >= 0 && f.Value.Substring(0, k).Trim('\'').Replace("''", "'") != h.Nombre) continue;
                    Rango? datos = Rango.Leer(f.Value.Substring(k + 1)), celda = Rango.Leer(donde.Value);
                    if (datos == null || celda == null) continue;
                    h.Minis[(long)celda.Value.F1 * 32768 + celda.Value.C1] = new Mini
                    {
                        Clase = tipo == "column" ? 1 : tipo == "stacked" ? 2 : 0,
                        Tinta = tinta,
                        Negativo = negativo,
                        MarcaNegativos = g.Si("negative", false),
                        Marcas = g.Si("markers", false),
                        Datos = datos.Value
                    };
                }
            }
        }

        private void LlenarMinis(Hoja h, List<Fila> filas)
        {
            if (h.Minis.Count == 0)
                return;
            var porNumero = new Dictionary<int, Fila>();
            foreach (Fila f in filas) porNumero[f.N] = f;
            foreach (Mini m in h.Minis.Values)
            {
                Rango r = m.Datos;
                var v = new List<double?>();
                for (int n = r.F1; n <= r.F2 && v.Count < 500; n++)
                    for (int c = r.C1; c <= r.C2 && v.Count < 500; c++)
                    {
                        Fila f;
                        int i = porNumero.TryGetValue(n, out f) ? f.Buscar(c) : -1;
                        v.Add(i >= 0 && f.Celdas[i].Tipo == Tipo.Numero ? f.Celdas[i].Valor : (double?)null);
                    }
                m.Valores = v.ToArray();
            }
        }

        // ------------------------------------------------------------ imágenes, formas y gráficos

        private void LeerDibujos(ZipArchive z, Hoja h, string parte, List<Fila> filas)
        {
            XDocument x = parte == null ? null : Doc(z, parte);
            if (x == null)
                return;
            List<Relacion> rel = Relaciones(z, parte);
            foreach (XElement a in x.Root.Elements())
            {
                var d = new Dibujo { C2 = -1 };
                XElement de = a.Hijo("from"), hasta = a.Hijo("to"), ext = a.Hijo("ext"), pos = a.Hijo("pos");
                if (de != null) Ancla(de, out d.C1, out d.DC1, out d.F1, out d.DF1);
                else if (pos != null) { d.DC1 = pos.Num("x", 0) / 9525; d.DF1 = pos.Num("y", 0) / 9525; }
                if (hasta != null) Ancla(hasta, out d.C2, out d.DC2, out d.F2, out d.DF2);
                else if (ext != null) { d.Ancho = ext.Num("cx", 0) / 9525; d.Alto = ext.Num("cy", 0) / 9525; }
                else continue;

                foreach (XElement objeto in a.Elements())
                    LeerObjeto(z, h, rel, filas, objeto, d, 0);
                // Los gráficos nuevos (cascada, mapa de árbol…) vienen envueltos: queda su recuadro.
                foreach (XElement alternativa in a.Hijos("AlternateContent"))
                    foreach (XElement objeto in alternativa.Hijo("Choice").Elements())
                        LeerObjeto(z, h, rel, filas, objeto, d, 0);
            }
        }

        /// <summary>Una imagen, gráfico, forma, línea o grupo; «sitio» trae el ancla y la parte que le toca.</summary>
        private void LeerObjeto(ZipArchive z, Hoja h, List<Relacion> rel, List<Fila> filas, XElement o, Dibujo sitio, int hondo)
        {
                Dibujo d = sitio.Copia();
                string clase = o.Name.LocalName;
                if (clase == "grpSp")
                {
                    XElement x = o.Hijo("grpSpPr").Hijo("xfrm");
                    XElement de = x.Hijo("chOff"), mide = x.Hijo("chExt");
                    if (de == null || mide == null || hondo > 8) return;
                    double x0 = de.Num("x", 0), y0 = de.Num("y", 0), w = Math.Max(1, mide.Num("cx", 1)), alto = Math.Max(1, mide.Num("cy", 1));
                    foreach (XElement hijo in o.Elements())
                    {
                        XElement suyo = hijo.Todos("xfrm").FirstOrDefault();
                        XElement en = suyo.Hijo("off"), tam = suyo.Hijo("ext");
                        if (en == null || tam == null || hijo.Name.LocalName == "grpSpPr") continue;
                        var parte = sitio.Copia();
                        parte.GX = sitio.GX + sitio.GAncho * (en.Num("x", 0) - x0) / w;
                        parte.GY = sitio.GY + sitio.GAlto * (en.Num("y", 0) - y0) / alto;
                        parte.GAncho = sitio.GAncho * tam.Num("cx", 0) / w;
                        parte.GAlto = sitio.GAlto * tam.Num("cy", 0) / alto;
                        LeerObjeto(z, h, rel, filas, hijo, parte, hondo + 1);
                    }
                    return;
                }
                XElement pic = clase == "pic" ? o : null, grafico = clase == "graphicFrame" ? o : null, sp = clase == "sp" || clase == "cxnSp" ? o : null;
                if (pic != null)
                {
                    string id = pic.Todos("blip").Select(b => b.Atr("embed")).FirstOrDefault();
                    string destino = rel.Where(q => q.Id == id && id != null).Select(q => q.Destino).FirstOrDefault();
                    Intentar(() => d.Imagen = Imagen(z, destino));
                    if (d.Imagen == null) d.Texto = Textos.Imagen;
                }
                else if (grafico != null)
                {
                    d.EsGrafico = true;
                    XElement c = grafico.Todos("chart").FirstOrDefault();
                    string id = c.Atr("id");
                    string titulo = null;
                    XDocument gx = null;
                    Intentar(() => gx = Doc(z, rel.Where(q => q.Id == id && id != null).Select(q => q.Destino).FirstOrDefault()));
                    Intentar(() => titulo = Titulo(gx));
                    Intentar(() =>
                    {
                        d.Grafico = Grafico.Leer(gx, Estilos.Paleta, f => DatosDe(h, filas, f));
                        if (d.Grafico != null) d.Grafico.Colores(Estilos.Paleta);
                    });
                    d.Texto = string.IsNullOrWhiteSpace(titulo) ? Textos.Grafico : Textos.Grafico + ": " + titulo.Trim();
                }
                else if (sp != null)
                {
                    XElement f = sp.Hijo("spPr");
                    Color? fondo = Estilos.Paleta.Dibujo(f.Hijo("solidFill").Primero());
                    d.Linea = Estilos.Paleta.Dibujo(f.Hijo("ln").Hijo("solidFill").Primero());
                    XElement est = sp.Hijo("style");
                    if (fondo == null && f.Hijo("noFill") == null && est != null) fondo = Estilos.Paleta.Dibujo(est.Hijo("fillRef").Primero());
                    if (fondo != null) d.Fondo = Liso(fondo.Value);
                    d.Texto = string.Join("\n", sp.Hijo("txBody").Hijos("p").Select(q => string.Concat(q.Todos("t").Select(t => t.Value))));
                    d.Tinta = Estilos.Paleta.Dibujo(sp.Todos("rPr").Select(q => q.Hijo("solidFill").Primero()).FirstOrDefault(q => q != null))
                        ?? (est == null ? null : Estilos.Paleta.Dibujo(est.Hijo("fontRef").Primero()));
                    string ancla = sp.Hijo("txBody").Hijo("bodyPr").Atr("anchor");
                    d.Vertical = ancla == "ctr" ? 1 : ancla == "b" ? 2 : 0;
                    d.Centrado = sp.Hijo("txBody").Hijos("p").Any(q => q.Hijo("pPr").Atr("algn") == "ctr");
                    XElement x = f.Hijo("xfrm");
                    d.VolteadoH = x != null && x.Si("flipH", false);
                    d.VolteadoV = x != null && x.Si("flipV", false);
                    string figura = f.Hijo("prstGeom").Atr("prst");
                    d.Figura = clase == "cxnSp" || figura == "line" ? 3 : figura == "ellipse" ? 1 : figura == "roundRect" ? 2 : 0;
                    if (d.Figura == 3 && d.Linea == null && est != null) d.Linea = Estilos.Paleta.Dibujo(est.Hijo("lnRef").Primero()) ?? Colors.Black;
                    if (d.Fondo == null && d.Linea == null && d.Texto.Length == 0) return;
                }
                else
                    return;
                h.Dibujos.Add(d);
        }

        /// <summary>Las celdas de una referencia a la propia hoja («Obra!$B$2:$B$9»); null si es de otra.</summary>
        private Datos DatosDe(Hoja h, List<Fila> filas, string referencia)
        {
            int k = referencia.LastIndexOf('!');
            if (k < 0 || referencia.Substring(0, k).Trim('\'').Replace("''", "'") != h.Nombre)
                return null;
            Rango? r = Rango.Leer(referencia.Substring(k + 1));
            if (r == null)
                return null;
            var textos = new List<string>();
            var numeros = new List<double?>();
            string formato = null;
            var porNumero = new Dictionary<int, Fila>();
            foreach (Fila f in filas)
                if (f.N >= r.Value.F1 && f.N <= r.Value.F2) porNumero[f.N] = f;
            int ultima = porNumero.Count == 0 ? r.Value.F1 : porNumero.Keys.Max();
            for (int n = r.Value.F1; n <= Math.Min(r.Value.F2, ultima) && textos.Count < 20000; n++)
                for (int c = r.Value.C1; c <= r.Value.C2 && textos.Count < 20000; c++)
                {
                    Fila f;
                    int i = porNumero.TryGetValue(n, out f) ? f.Buscar(c) : -1;
                    var celda = i < 0 ? new Celda() : f.Celdas[i];
                    Formato formatoCelda = Estilos[celda.Estilo].Formato;
                    string t = null;
                    if (celda.Tipo == Tipo.Numero)
                    {
                        t = formatoCelda.Numero(celda.Valor, Desde1904).Texto;
                        if (formato == null) formato = Estilos.Codigo(celda.Estilo);
                    }
                    else if (celda.Tipo == Tipo.Compartido || celda.Tipo == Tipo.Suelto)
                        t = Texto(celda).ToString();
                    textos.Add(t);
                    numeros.Add(celda.Tipo == Tipo.Numero ? celda.Valor : (double?)null);
                }
            return new Datos { Textos = textos.ToArray(), Numeros = numeros.ToArray(), Formato = formato ?? "General" };
        }

        private static void Ancla(XElement e, out int col, out double dc, out int fila, out double df)
        {
            Func<string, double> n = s =>
            {
                XElement h = e.Hijo(s);
                return h == null ? 0 : Doble(h.Value);
            };
            col = (int)n("col");
            fila = (int)n("row");
            dc = n("colOff") / 9525;
            df = n("rowOff") / 9525;
        }

        private ImageSource Imagen(ZipArchive z, string parte)
        {
            string x = parte == null ? "" : Path.GetExtension(parte).ToLowerInvariant();
            if (x == ".svg")
                return null;
            using (Stream s = Abrir(z, parte))
            {
                if (s == null) return null;
                var m = new MemoryStream();
                s.CopyTo(m);
                m.Position = 0;
                if (x == ".emf" || x == ".wmf")
                    return Metaarchivo(m);
                int ancho = BitmapDecoder.Create(m, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0].PixelWidth;
                m.Position = 0;
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (ancho > 2000) b.DecodePixelWidth = 2000;
                b.StreamSource = m;
                b.EndInit();
                b.Freeze();
                return b;
            }
        }

        /// <summary>Los dibujos vectoriales de Windows (EMF, WMF) los pinta GDI+.</summary>
        private static ImageSource Metaarchivo(Stream s)
        {
            using (var origen = new System.Drawing.Imaging.Metafile(s))
            {
                double k = Math.Min(3, 1600.0 / Math.Max(1, Math.Max(origen.Width, origen.Height)));
                int w = Math.Max(1, (int)(origen.Width * k)), h = Math.Max(1, (int)(origen.Height * k));
                using (var lienzo = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                {
                    using (var g = System.Drawing.Graphics.FromImage(lienzo))
                        g.DrawImage(origen, 0, 0, w, h);
                    var datos = lienzo.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, lienzo.PixelFormat);
                    try
                    {
                        BitmapSource b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, datos.Scan0, datos.Stride * h, datos.Stride);
                        b.Freeze();
                        return b;
                    }
                    finally { lienzo.UnlockBits(datos); }
                }
            }
        }

        private static string Titulo(XDocument x)
        {
            if (x == null)
                return null;
            XElement t = x.Root.Todos("title").FirstOrDefault(e => e.Parent.Name.LocalName == "chart");
            string s = t == null ? null : string.Concat(t.Todos("t").Select(e => e.Value));
            if (!string.IsNullOrEmpty(s))
                return s;
            List<XElement> series = x.Root.Todos("ser").ToList();
            return series.Count == 1 ? series[0].Hijo("tx").Todos("v").Select(e => e.Value).FirstOrDefault() : null;
        }
    }

    internal static class XmlPrimero
    {
        public static XElement Primero(this XElement e)
        {
            return e == null ? null : e.Elements().FirstOrDefault();
        }
    }
}
