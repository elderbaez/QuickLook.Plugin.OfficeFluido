using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Media;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>Un valor ya escrito según su formato.</summary>
    internal struct Escrito
    {
        public string Texto;
        /// <summary>El color que pide el formato ([Rojo]…), si pide alguno.</summary>
        public Color? Tinta;
        /// <summary>Dónde va el relleno («* » de los formatos de contabilidad); -1 si no hay.</summary>
        public int Relleno;
        /// <summary>No se puede escribir (fecha negativa): Excel llena la celda de almohadillas.</summary>
        public bool Imposible;

        public Escrito(string texto)
        {
            Texto = texto;
            Tinta = null;
            Relleno = -1;
            Imposible = false;
        }
    }

    /// <summary>Un código de formato de Excel («#,##0.00 €;[Red]-#,##0.00 €»), ya descompuesto.</summary>
    internal sealed class Formato
    {
        private enum Clase { Literal, Digito, Punto, Coma, Porciento, Exponente, Fecha, Transcurrido, AmPm, Texto, Relleno, Barra, General }

        private struct Pieza
        {
            public Clase Clase;
            public string S;
            public Pieza(Clase c, string s) { Clase = c; S = s; }
        }

        private sealed class Seccion
        {
            public List<Pieza> Piezas = new List<Pieza>();
            public Color? Tinta;
            public string Op;
            public double Limite;
            public CultureInfo Cultura;
            public string Sistema; // F800 = fecha larga del sistema; F400 = hora
            public bool EsFecha, EsTexto;

            public bool Cumple(double v)
            {
                switch (Op)
                {
                    case "<": return v < Limite;
                    case "<=": return v <= Limite;
                    case ">": return v > Limite;
                    case ">=": return v >= Limite;
                    case "=": return v == Limite;
                    case "<>": return v != Limite;
                    default: return true;
                }
            }
        }

        private static readonly Dictionary<string, Formato> Hechos = new Dictionary<string, Formato>();
        private readonly List<Seccion> _secciones = new List<Seccion>();
        public readonly bool EsGeneral;

        public bool EsFecha { get { return _secciones.Count > 0 && _secciones[0].EsFecha; } }
        public bool EsPorcentaje { get { return _secciones.Count > 0 && _secciones[0].Piezas.Any(p => p.Clase == Clase.Porciento); } }

        public static Formato De(string codigo)
        {
            lock (Hechos)
            {
                Formato f;
                if (!Hechos.TryGetValue(codigo, out f))
                    Hechos[codigo] = f = new Formato(codigo);
                return f;
            }
        }

        /// <summary>Los formatos que Excel numera y no escribe en el fichero.</summary>
        public static string DeFabrica(int id)
        {
            DateTimeFormatInfo d = CultureInfo.CurrentCulture.DateTimeFormat;
            switch (id)
            {
                case 1: return "0";
                case 2: return "0.00";
                case 3: return "#,##0";
                case 4: return "#,##0.00";
                case 9: return "0%";
                case 10: return "0.00%";
                case 11: return "0.00E+00";
                case 12: return "# ?/?";
                case 13: return "# ??/??";
                case 14: return FechaDelSistema(d);
                case 15: return "d-mmm-yy";
                case 16: return "d-mmm";
                case 17: return "mmm-yy";
                case 18: return "h:mm AM/PM";
                case 19: return "h:mm:ss AM/PM";
                case 20: return "h:mm";
                case 21: return (d.LongTimePattern.StartsWith("HH", StringComparison.Ordinal) ? "hh" : "h") + ":mm:ss";
                case 22: return FechaDelSistema(d) + " h:mm";
                case 37: return "#,##0 ;(#,##0)";
                case 38: return "#,##0 ;[Red](#,##0)";
                case 39: return "#,##0.00;(#,##0.00)";
                case 40: return "#,##0.00;[Red](#,##0.00)";
                case 45: return "mm:ss";
                case 46: return "[h]:mm:ss";
                case 47: return "mm:ss.0";
                case 48: return "##0.0E+0";
                case 49: return "@";
                default: return "General";
            }
        }

        private static string FechaDelSistema(DateTimeFormatInfo d)
        {
            return d.ShortDatePattern.Replace("'", "\"").ToLowerInvariant();
        }

        private Formato(string codigo)
        {
            EsGeneral = codigo.Length == 0 || codigo.Equals("General", StringComparison.OrdinalIgnoreCase);
            if (EsGeneral)
                return;
            foreach (string s in Partir(codigo))
                _secciones.Add(Leer(s));
        }

        private static IEnumerable<string> Partir(string c)
        {
            var b = new StringBuilder();
            bool comillas = false;
            for (int i = 0; i < c.Length; i++)
            {
                if (c[i] == '"')
                    comillas = !comillas;
                if (!comillas && (c[i] == '\\' || c[i] == '_' || c[i] == '*') && i + 1 < c.Length)
                {
                    b.Append(c[i]).Append(c[++i]);
                    continue;
                }
                if (c[i] == ';' && !comillas)
                {
                    yield return b.ToString();
                    b.Clear();
                    continue;
                }
                b.Append(c[i]);
            }
            yield return b.ToString();
        }

        private static Seccion Leer(string c)
        {
            var s = new Seccion();
            List<Pieza> p = s.Piezas;
            for (int i = 0; i < c.Length; i++)
            {
                char x = c[i], m = char.ToLowerInvariant(x);
                if (x == '"')
                {
                    int fin = c.IndexOf('"', i + 1);
                    if (fin < 0) fin = c.Length;
                    p.Add(new Pieza(Clase.Literal, c.Substring(i + 1, fin - i - 1)));
                    i = fin;
                }
                else if (x == '\\')
                {
                    if (++i < c.Length) p.Add(new Pieza(Clase.Literal, c[i].ToString()));
                }
                else if (x == '_')
                {
                    i++;
                    p.Add(new Pieza(Clase.Literal, "\u00A0")); // un hueco del ancho de ese carácter, más o menos
                }
                else if (x == '*')
                {
                    if (++i < c.Length) p.Add(new Pieza(Clase.Relleno, c[i].ToString()));
                }
                else if (x == '[')
                {
                    int fin = c.IndexOf(']', i);
                    if (fin < 0) break;
                    Corchetes(s, c.Substring(i + 1, fin - i - 1));
                    i = fin;
                }
                else if (x == '0' || x == '#' || x == '?')
                    p.Add(new Pieza(Clase.Digito, x.ToString()));
                else if (x == '.')
                    p.Add(new Pieza(Clase.Punto, "."));
                else if (x == ',')
                    p.Add(new Pieza(Clase.Coma, ","));
                else if (x == '%')
                    p.Add(new Pieza(Clase.Porciento, "%"));
                else if (x == '@')
                {
                    s.EsTexto = true;
                    p.Add(new Pieza(Clase.Texto, "@"));
                }
                else if (x == '/')
                    p.Add(new Pieza(Clase.Barra, "/"));
                else if (m == 'e' && i + 1 < c.Length && (c[i + 1] == '+' || c[i + 1] == '-'))
                    p.Add(new Pieza(Clase.Exponente, c[++i].ToString()));
                else if (string.Compare(c, i, "General", 0, 7, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    p.Add(new Pieza(Clase.General, ""));
                    i += 6;
                }
                else if (string.Compare(c, i, "AM/PM", 0, 5, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    p.Add(new Pieza(Clase.AmPm, "AM/PM"));
                    s.EsFecha = true;
                    i += 4;
                }
                else if (string.Compare(c, i, "A/P", 0, 3, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    p.Add(new Pieza(Clase.AmPm, "A/P"));
                    s.EsFecha = true;
                    i += 2;
                }
                else if (m == 'y' || m == 'm' || m == 'd' || m == 'h' || m == 's' || m == 'e')
                {
                    int n = i;
                    while (n < c.Length && char.ToLowerInvariant(c[n]) == m) n++;
                    p.Add(new Pieza(Clase.Fecha, m == 'e' ? "yyyy" : new string(m, n - i)));
                    s.EsFecha = true;
                    i = n - 1;
                }
                else
                    p.Add(new Pieza(Clase.Literal, x.ToString()));
            }
            if (s.EsFecha)
                Minutos(p);
            return s;
        }

        private static void Corchetes(Seccion s, string d)
        {
            if (d.Length == 0)
                return;
            if (d[0] == '$')
            {
                int g = d.LastIndexOf('-');
                string simbolo = g < 0 ? d.Substring(1) : d.Substring(1, g - 1);
                if (simbolo.Length > 0)
                    s.Piezas.Add(new Pieza(Clase.Literal, simbolo));
                int id;
                if (g >= 0 && int.TryParse(d.Substring(g + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id))
                {
                    id &= 0xFFFF;
                    if (id == 0xF800 || id == 0xF400)
                    {
                        s.Sistema = id == 0xF800 ? "D" : "T";
                        s.EsFecha = true;
                    }
                    else if (id != 0)
                    {
                        try { s.Cultura = CultureInfo.GetCultureInfo(id); }
                        catch (ArgumentException) { }
                    }
                }
                return;
            }
            if (d[0] == '<' || d[0] == '>' || d[0] == '=')
            {
                int n = d.Length > 1 && (d[1] == '=' || d[1] == '>') ? 2 : 1;
                double v;
                if (double.TryParse(d.Substring(n), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                {
                    s.Op = d.Substring(0, n);
                    s.Limite = v;
                }
                return;
            }
            char m = char.ToLowerInvariant(d[0]);
            if ((m == 'h' || m == 'm' || m == 's') && d.All(x => char.ToLowerInvariant(x) == m))
            {
                s.Piezas.Add(new Pieza(Clase.Transcurrido, d.ToLowerInvariant()));
                s.EsFecha = true;
                return;
            }
            switch (d.ToLowerInvariant())
            {
                case "red": s.Tinta = Colors.Red; break;
                case "blue": s.Tinta = Colors.Blue; break;
                case "green": s.Tinta = Color.FromRgb(0, 255, 0); break;
                case "black": s.Tinta = Colors.Black; break;
                case "white": s.Tinta = Colors.White; break;
                case "yellow": s.Tinta = Colors.Yellow; break;
                case "cyan": s.Tinta = Colors.Cyan; break;
                case "magenta": s.Tinta = Colors.Magenta; break;
                default:
                    int n;
                    if (d.StartsWith("color", StringComparison.OrdinalIgnoreCase) && int.TryParse(d.Substring(5), out n) && n >= 1 && n <= 56)
                        s.Tinta = Paleta.Indexado(n + 7);
                    break;
            }
        }

        /// <summary>«m» son minutos si va detrás de una hora o delante de unos segundos.</summary>
        private static void Minutos(List<Pieza> p)
        {
            for (int i = 0; i < p.Count; i++)
            {
                if (p[i].Clase != Clase.Fecha || p[i].S[0] != 'm' || p[i].S.Length > 2)
                    continue;
                int a = i - 1, b = i + 1;
                while (a >= 0 && !EsTiempo(p[a])) a--;
                while (b < p.Count && !EsTiempo(p[b])) b++;
                if ((a >= 0 && p[a].S[0] == 'h') || (b < p.Count && p[b].S[0] == 's'))
                    p[i] = new Pieza(Clase.Fecha, p[i].S.Replace('m', 'n'));
            }
        }

        private static bool EsTiempo(Pieza p)
        {
            return p.Clase == Clase.Fecha || p.Clase == Clase.Transcurrido;
        }

        public Escrito Texto(string t)
        {
            Seccion s = EsGeneral ? null : _secciones.Count >= 4 ? _secciones[3] : _secciones.Count == 1 && _secciones[0].EsTexto ? _secciones[0] : null;
            if (s == null)
                return new Escrito(t);
            var e = new Escrito { Relleno = -1, Tinta = s.Tinta };
            var b = new StringBuilder();
            foreach (Pieza p in s.Piezas)
            {
                if (p.Clase == Clase.Texto) b.Append(t);
                else if (p.Clase == Clase.Relleno) e.Relleno = b.Length;
                else if (p.Clase == Clase.Literal) b.Append(p.S);
            }
            e.Texto = b.ToString();
            return e;
        }

        public Escrito Numero(double v, bool desde1904)
        {
            if (EsGeneral)
                return new Escrito(General(v, 11));
            Seccion s = null;
            bool signo = v < 0;
            int n = Math.Min(3, _secciones.Count);
            if (_secciones.Take(n).Any(x => x.Op != null))
            {
                for (int i = 0; i < n && s == null; i++)
                    if (_secciones[i].Op != null ? _secciones[i].Cumple(v) : i == n - 1 || (i == 1 && v < 0))
                    {
                        s = _secciones[i];
                        if (s.Op != null && s.Op[0] == '<' && s.Limite <= 0)
                            signo = false;
                    }
                if (s == null)
                    return new Escrito("") { Imposible = true };
            }
            else if (n == 1)
                s = _secciones[0];
            else if (v < 0)
            {
                s = _secciones[1];
                signo = false;
            }
            else
                s = n == 3 && v == 0 ? _secciones[2] : _secciones[0];

            if (s.EsFecha)
                return Fecha(s, v, desde1904);
            if (s.EsTexto)
                return new Escrito(General(v, 11)) { Tinta = s.Tinta };
            return Cifras(s, Math.Abs(v), signo);
        }

        // ------------------------------------------------------------ números

        private static Escrito Cifras(Seccion s, double v, bool signo)
        {
            List<Pieza> p = s.Piezas;
            NumberFormatInfo nf = CultureInfo.CurrentCulture.NumberFormat;
            var e = new Escrito { Relleno = -1, Tinta = s.Tinta };
            var b = new StringBuilder();

            if (!p.Any(x => x.Clase == Clase.Digito))
            {
                // Solo literales, o General con adornos.
                bool puesto = false;
                foreach (Pieza x in p)
                {
                    if (x.Clase == Clase.Relleno) e.Relleno = b.Length;
                    else if (x.Clase == Clase.General)
                    {
                        if (signo && !puesto) b.Append(nf.NegativeSign);
                        puesto = true;
                        b.Append(General(v, 11));
                    }
                    else b.Append(x.S);
                }
                e.Texto = (signo && !puesto && b.Length > 0 ? nf.NegativeSign : "") + b;
                return e;
            }

            int barra = p.FindIndex(x => x.Clase == Clase.Barra);
            if (barra > 0 && p.Take(barra).Any(x => x.Clase == Clase.Digito))
            {
                e.Texto = (signo ? nf.NegativeSign : "") + Quebrado(p, barra, v);
                return e;
            }

            int exp = p.FindIndex(x => x.Clase == Clase.Exponente);
            int finCifras = exp >= 0 ? exp : p.Count;
            int punto = p.FindIndex(x => x.Clase == Clase.Punto);
            if (punto > finCifras) punto = -1;
            int finEntera = punto >= 0 ? punto : finCifras;
            int ultimoEntero = p.FindLastIndex(finEntera - 1 < 0 ? 0 : finEntera - 1, x => x.Clase == Clase.Digito);
            int primero = p.FindIndex(x => x.Clase == Clase.Digito);
            int ultimo = p.FindLastIndex(finCifras - 1, x => x.Clase == Clase.Digito);
            int decimales = punto < 0 ? 0 : p.Skip(punto).Take(finCifras - punto).Count(x => x.Clase == Clase.Digito);
            bool miles = false;
            for (int i = 0; i < p.Count; i++)
            {
                if (p[i].Clase == Clase.Porciento) v *= 100;
                if (p[i].Clase != Clase.Coma) continue;
                if (i > primero && i < ultimoEntero) miles = true;
                else if (i > ultimo || (i > ultimoEntero && i < finEntera)) v /= 1000;
            }

            int exponente = 0;
            if (exp >= 0)
            {
                int enteros = Math.Max(1, p.Take(finEntera).Count(x => x.Clase == Clase.Digito));
                if (v != 0)
                {
                    exponente = (int)Math.Floor(Math.Log10(v));
                    exponente = enteros == 1 ? exponente : (int)Math.Floor((double)exponente / enteros) * enteros;
                    double k = v / Math.Pow(10, exponente);
                    if (Math.Round(k, Math.Min(15, decimales)) >= Math.Pow(10, enteros))
                    {
                        exponente += enteros;
                        k = v / Math.Pow(10, exponente);
                    }
                    v = k;
                }
            }

            string ent, dec;
            Redondear(v, decimales, out ent, out dec);
            if (ent == "0") ent = "";
            if (signo && ent.Length == 0 && dec.All(c => c == '0'))
                signo = false; // -0,001 con dos decimales es 0,00

            // La parte entera se llena de derecha a izquierda.
            var piezas = new string[p.Count];
            int resto = ent.Length, puestas = 0;
            int primerEntero = p.FindIndex(x => x.Clase == Clase.Digito);
            for (int i = finEntera - 1; i >= 0; i--)
            {
                if (p[i].Clase != Clase.Digito) continue;
                var g = new StringBuilder();
                do
                {
                    string d = resto > 0 ? ent[--resto].ToString() : p[i].S == "0" ? "0" : p[i].S == "?" ? "\u2007" : "";
                    if (d.Length > 0 && miles && puestas > 0 && puestas % 3 == 0)
                        g.Insert(0, d == "\u2007" ? "\u2007" : nf.NumberGroupSeparator);
                    g.Insert(0, d);
                    if (d.Length > 0) puestas++;
                } while (i == primerEntero && resto > 0);
                piezas[i] = g.ToString();
            }
            if (punto >= 0)
            {
                int util = dec.TrimEnd('0').Length, k = 0;
                for (int i = punto; i < finCifras; i++)
                    if (p[i].Clase == Clase.Digito)
                    {
                        piezas[i] = k < util || p[i].S == "0" ? dec[k].ToString() : p[i].S == "?" ? "\u2007" : "";
                        k++;
                    }
            }
            if (exp >= 0)
            {
                int cifras = p.Skip(exp).Count(x => x.Clase == Clase.Digito);
                string t = Math.Abs(exponente).ToString(CultureInfo.InvariantCulture).PadLeft(cifras, '0');
                bool primera = true;
                for (int i = exp + 1; i < p.Count; i++)
                    if (p[i].Clase == Clase.Digito)
                    {
                        piezas[i] = primera ? t : "";
                        primera = false;
                    }
                piezas[exp] = "E" + (exponente < 0 ? "-" : p[exp].S == "+" ? "+" : "");
            }

            for (int i = 0; i < p.Count; i++)
                switch (p[i].Clase)
                {
                    case Clase.Digito:
                    case Clase.Exponente: b.Append(piezas[i]); break;
                    case Clase.Punto: b.Append(nf.NumberDecimalSeparator); break;
                    case Clase.Coma: break;
                    case Clase.Relleno: e.Relleno = b.Length; break;
                    case Clase.General: break;
                    default: b.Append(p[i].S); break;
                }
            if (signo)
            {
                b.Insert(0, nf.NegativeSign);
                if (e.Relleno >= 0) e.Relleno++;
            }
            e.Texto = b.ToString();
            return e;
        }

        private static void Redondear(double v, int decimales, out string ent, out string dec)
        {
            string t;
            if (v < 7e27)
            {
                // Pasar por decimal deja 15 cifras significativas, como Excel.
                decimal d = Math.Round((decimal)v, Math.Min(28, decimales), MidpointRounding.AwayFromZero);
                t = d.ToString("F" + decimales, CultureInfo.InvariantCulture);
            }
            else
                t = v.ToString("F" + decimales, CultureInfo.InvariantCulture);
            int q = t.IndexOf('.');
            ent = q < 0 ? t : t.Substring(0, q);
            dec = q < 0 ? "" : t.Substring(q + 1);
        }

        private static string Quebrado(List<Pieza> p, int barra, double v)
        {
            // Entero (si hay dos grupos de cifras antes de la barra), numerador y denominador.
            int fin = barra - 1;
            while (fin >= 0 && p[fin].Clase != Clase.Digito) fin--;
            int ini = fin;
            while (ini > 0 && p[ini - 1].Clase == Clase.Digito) ini--;
            bool conEntero = p.Take(ini).Any(x => x.Clase == Clase.Digito);
            string den = "";
            int huecos = 0;
            for (int i = barra + 1; i < p.Count; i++)
            {
                if (p[i].Clase == Clase.Digito) { huecos++; den += p[i].S == "0" ? "0" : ""; }
                else if (p[i].Clase == Clase.Literal && p[i].S.Length == 1 && char.IsDigit(p[i].S[0])) den += p[i].S;
                else break;
            }
            double entero = conEntero ? Math.Floor(v) : 0, f = v - entero;
            long mejorN = 0, mejorD = 1;
            long fijo;
            if (den.Trim('0').Length > 0 && long.TryParse(den, out fijo) && fijo > 0)
            {
                mejorD = fijo;
                mejorN = (long)Math.Round(f * fijo);
            }
            else
            {
                double error = double.MaxValue;
                long tope = (long)Math.Pow(10, Math.Min(3, Math.Max(1, huecos)));
                for (long d = 1; d < tope; d++)
                {
                    long n = (long)Math.Round(f * d);
                    double x = Math.Abs(f - (double)n / d);
                    if (x < error - 1e-12) { error = x; mejorN = n; mejorD = d; }
                }
            }
            if (conEntero && mejorN == mejorD) { entero++; mejorN = 0; }
            if (conEntero && mejorN == 0)
                return entero.ToString("F0", CultureInfo.InvariantCulture);
            return (conEntero && entero > 0 ? entero.ToString("F0", CultureInfo.InvariantCulture) + " " : "") + mejorN + "/" + mejorD;
        }

        /// <summary>El formato General: tantas cifras como quepan en «largo» caracteres.</summary>
        public static string General(double v, int largo)
        {
            if (v == 0)
                return "0";
            CultureInfo c = CultureInfo.CurrentCulture;
            double a = Math.Abs(v);
            if (a < Math.Pow(10, Math.Min(11, largo)) && (a >= 1e-4 || (largo >= 11 && a >= 1e-9 && Math.Round(a, 9) == a)))
            {
                int enteras = a < 1 ? 1 : (int)Math.Floor(Math.Log10(a)) + 1;
                int dec = Math.Max(0, Math.Min(15, largo - enteras - 1));
                decimal d = Math.Round((decimal)v, dec, MidpointRounding.AwayFromZero);
                return d.ToString("0.###############", c);
            }
            int m = Math.Max(0, Math.Min(5, largo - 6));
            return v.ToString("0." + new string('#', m) + "E+00", c);
        }

        // ------------------------------------------------------------ fechas

        public static bool AFecha(double v, bool desde1904, out DateTime t)
        {
            t = DateTime.MinValue;
            if (desde1904) v += 1462;
            if (!(v >= 0) || v >= 2958466)
                return false;
            // Excel cree que 1900 fue bisiesto: antes de marzo hay un día de diferencia.
            t = new DateTime(1899, 12, v < 60 ? 31 : 30).AddDays(Math.Floor(v));
            t = t.AddMilliseconds(Math.Round((v - Math.Floor(v)) * 86400000));
            return true;
        }

        private static Escrito Fecha(Seccion s, double v, bool desde1904)
        {
            DateTime t;
            if (!AFecha(v, desde1904, out t))
                return new Escrito("") { Imposible = true };
            CultureInfo c = s.Cultura ?? CultureInfo.CurrentCulture;
            if (s.Sistema != null)
                return new Escrito(t.ToString(s.Sistema, CultureInfo.CurrentCulture)) { Tinta = s.Tinta };

            // Decimales de segundo: «ss.00».
            int fraccion = 0;
            for (int i = 1; i < s.Piezas.Count; i++)
                if (s.Piezas[i].Clase == Clase.Punto && s.Piezas[i - 1].Clase != Clase.Literal)
                    fraccion = s.Piezas.Skip(i + 1).TakeWhile(p => p.Clase == Clase.Digito).Count();
            double paso = Math.Pow(10, -Math.Min(3, fraccion));
            double total = Math.Round(Math.Abs(v) * 86400 / paso) * paso;
            t = t.Date.AddSeconds(Math.Round(t.TimeOfDay.TotalSeconds / paso) * paso);
            bool doce = s.Piezas.Any(p => p.Clase == Clase.AmPm);

            var e = new Escrito { Relleno = -1, Tinta = s.Tinta };
            var b = new StringBuilder();
            bool trasPunto = false;
            // El calendario de Excel tiene un 0 de enero y un 29 de febrero de 1900, y hasta ahí los días de la semana van corridos.
            double serie = desde1904 ? 61 : Math.Floor(v);
            int dia = serie == 0 ? 0 : serie == 60 ? 29 : t.Day, mes = serie == 0 ? 1 : serie == 60 ? 2 : t.Month, ano = serie == 0 ? 1900 : t.Year;
            DayOfWeek semana = serie < 60 ? (DayOfWeek)(((int)t.DayOfWeek + 6) % 7) : t.DayOfWeek;
            foreach (Pieza p in s.Piezas)
            {
                switch (p.Clase)
                {
                    case Clase.Fecha: b.Append(Parte(p.S, t, dia, mes, ano, semana, c, doce)); break;
                    case Clase.Transcurrido:
                        double k = p.S[0] == 'h' ? 3600 : p.S[0] == 'm' ? 60 : 1;
                        b.Append(Math.Floor(total / k + 1e-9).ToString(new string('0', p.S.Length), CultureInfo.InvariantCulture));
                        break;
                    case Clase.AmPm:
                        bool tarde = t.Hour >= 12;
                        string marca = tarde ? c.DateTimeFormat.PMDesignator : c.DateTimeFormat.AMDesignator;
                        b.Append(p.S == "A/P" ? (tarde ? "P" : "A") : marca.Length > 0 ? marca : tarde ? "PM" : "AM");
                        break;
                    case Clase.Punto:
                        b.Append(fraccion > 0 ? CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator : ".");
                        if (fraccion > 0) b.Append(t.Millisecond.ToString("000").PadRight(fraccion, '0').Substring(0, fraccion));
                        trasPunto = true;
                        break;
                    case Clase.Digito: if (!trasPunto) b.Append(p.S); break;
                    case Clase.Barra: b.Append(CultureInfo.CurrentCulture.DateTimeFormat.DateSeparator); break;
                    case Clase.Relleno: e.Relleno = b.Length; break;
                    default: b.Append(p.S); break;
                }
            }
            e.Texto = b.ToString();
            return e;
        }

        private static string Parte(string p, DateTime t, int dia, int mes, int ano, DayOfWeek semana, CultureInfo c, bool doce)
        {
            switch (p[0])
            {
                case 'y': return p.Length <= 2 ? (ano % 100).ToString("00") : ano.ToString("0000");
                case 'm':
                    if (p.Length <= 2) return mes.ToString(p.Length == 1 ? "0" : "00");
                    if (p.Length == 3) return c.DateTimeFormat.GetAbbreviatedMonthName(mes).TrimEnd('.');
                    string nombre = c.DateTimeFormat.GetMonthName(mes);
                    return p.Length == 5 ? nombre.Substring(0, 1) : nombre;
                case 'd':
                    if (p.Length <= 2) return dia.ToString(p.Length == 1 ? "0" : "00");
                    return p.Length == 3 ? c.DateTimeFormat.GetAbbreviatedDayName(semana).TrimEnd('.') : c.DateTimeFormat.GetDayName(semana);
                case 'h':
                    int h = doce ? (t.Hour + 11) % 12 + 1 : t.Hour;
                    return h.ToString(p.Length == 1 ? "0" : "00");
                case 'n': return t.Minute.ToString(p.Length == 1 ? "0" : "00");
                default: return t.Second.ToString(p.Length == 1 ? "0" : "00");
            }
        }
    }
}
