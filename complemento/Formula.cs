using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>
    /// Las fórmulas de los formatos condicionales: operadores, referencias a la propia hoja y las
    /// funciones habituales en ellos. Con cualquier otra cosa no se compila y la regla no se aplica.
    /// Los valores son null (celda vacía), double, string, bool, Fallo o un Area.
    /// </summary>
    internal static class Formula
    {
        public sealed class Fallo
        {
            public static readonly Fallo Valor = new Fallo();
        }

        public sealed class Area
        {
            public int F1, C1, F2, C2;
            public string Clave { get { return F1 + "," + C1 + "," + F2 + "," + C2; } }
        }

        public sealed class Contexto
        {
            public Func<int, int, Celda> Celda;
            public Func<Celda, string> Texto;
            /// <summary>Las filas de la hoja, ordenadas.</summary>
            public List<Fila> Filas;
            public int Fila, Col, DesvioF, DesvioC;
            public bool Desde1904;
            /// <summary>Lo ya contado sobre rangos enteros, para no recorrerlos en cada celda.</summary>
            public readonly Dictionary<string, object> Hecho = new Dictionary<string, object>();
        }

        public delegate object Nodo(Contexto x);

        private static readonly Regex Piezas = new Regex(
            @"\G\s*(?:(?<texto>""(?:[^""]|"""")*"")|(?<area>\$?[A-Z]{1,3}\$?\d{1,7}(?::\$?[A-Z]{1,3}\$?\d{1,7})?(?![\w(!])|\$?[A-Z]{1,3}:\$?[A-Z]{1,3}(?![\w(!])|\$?\d{1,7}:\$?\d{1,7})" +
            @"|(?<num>\d+(?:\.\d*)?(?:[Ee][+-]?\d+)?|\.\d+)|(?<func>(?:_xlfn\.)?[A-Za-z][A-Za-z0-9.]*)\(|(?<log>TRUE|FALSE)(?![\w])|(?<op><>|<=|>=|[-+*/^&=<>%(),]))\s*");

        private struct Pieza { public string Clase, S; }

        public static Nodo Compilar(string f)
        {
            if (string.IsNullOrEmpty(f) || f.Length > 4000)
                return null;
            f = f.TrimStart('=');
            var v = new List<Pieza>();
            int i = 0;
            while (i < f.Length)
            {
                Match m = Piezas.Match(f, i);
                if (!m.Success || m.Length == 0)
                    return null; // nombres, otras hojas, matrices…
                foreach (string g in new[] { "texto", "area", "num", "func", "log", "op" })
                    if (m.Groups[g].Success) { v.Add(new Pieza { Clase = g, S = m.Groups[g].Value }); break; }
                i += m.Length;
            }
            try
            {
                int n = 0;
                Nodo r = Expresion(v, ref n, 0);
                return n == v.Count ? r : null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
        }

        // Precedencia: comparar < & < + - < * / < ^
        private static int Nivel(string op)
        {
            switch (op)
            {
                case "=": case "<>": case "<": case ">": case "<=": case ">=": return 1;
                case "&": return 2;
                case "+": case "-": return 3;
                case "*": case "/": return 4;
                case "^": return 5;
                default: return 0;
            }
        }

        private static bool Es(List<Pieza> v, int n, string op)
        {
            return n < v.Count && v[n].Clase == "op" && v[n].S == op;
        }

        private static Nodo Expresion(List<Pieza> v, ref int n, int minimo)
        {
            Nodo a = Unario(v, ref n);
            while (n < v.Count && v[n].Clase == "op")
            {
                string op = v[n].S;
                int p = Nivel(op);
                if (p == 0 || p <= minimo) break;
                n++;
                Nodo b = Expresion(v, ref n, p), izq = a;
                a = x => Operar(op, Uno(izq(x), x), Uno(b(x), x));
            }
            return a;
        }

        private static Nodo Unario(List<Pieza> v, ref int n)
        {
            if (Es(v, n, "-"))
            {
                n++;
                Nodo a = Unario(v, ref n);
                return x => { double d; return Numero(Uno(a(x), x), out d) ? (object)(-d) : Fallo.Valor; };
            }
            if (Es(v, n, "+")) { n++; return Unario(v, ref n); }
            Nodo r = Primario(v, ref n);
            while (Es(v, n, "%"))
            {
                n++;
                Nodo a = r;
                r = x => { double d; return Numero(Uno(a(x), x), out d) ? (object)(d / 100) : Fallo.Valor; };
            }
            return r;
        }

        private static Nodo Primario(List<Pieza> v, ref int n)
        {
            if (n >= v.Count) throw new NotSupportedException();
            Pieza p = v[n++];
            switch (p.Clase)
            {
                case "num":
                    double d = double.Parse(p.S, CultureInfo.InvariantCulture);
                    return x => d;
                case "texto":
                    string t = p.S.Substring(1, p.S.Length - 2).Replace("\"\"", "\"");
                    return x => t;
                case "log":
                    bool b = p.S == "TRUE";
                    return x => b;
                case "area":
                    return Referencia(p.S);
                case "func":
                    var args = new List<Nodo>();
                    if (!Es(v, n, ")"))
                        while (true)
                        {
                            args.Add(Expresion(v, ref n, 0));
                            if (!Es(v, n, ",")) break;
                            n++;
                        }
                    if (!Es(v, n, ")")) throw new NotSupportedException();
                    n++;
                    return Funcion(p.S.Replace("_xlfn.", "").ToUpperInvariant(), args.ToArray());
                default:
                    if (p.S != "(") throw new NotSupportedException();
                    Nodo dentro = Expresion(v, ref n, 0);
                    if (!Es(v, n, ")")) throw new NotSupportedException();
                    n++;
                    return dentro;
            }
        }

        private static Nodo Referencia(string s)
        {
            string[] p = s.Split(':');
            int f1, c1, f2, c2;
            Rango.Ref(p[0], out f1, out c1);
            Rango.Ref(p[p.Length - 1], out f2, out c2);
            bool ff1 = p[0].LastIndexOf('$') > 0 || (c1 == 0 && p[0].StartsWith("$", StringComparison.Ordinal)), fc1 = c1 > 0 && p[0].StartsWith("$", StringComparison.Ordinal);
            string q = p[p.Length - 1];
            bool ff2 = q.LastIndexOf('$') > 0 || (c2 == 0 && q.StartsWith("$", StringComparison.Ordinal)), fc2 = c2 > 0 && q.StartsWith("$", StringComparison.Ordinal);
            return x =>
            {
                var a = new Area
                {
                    F1 = f1 == 0 ? 1 : f1 + (ff1 ? 0 : x.DesvioF),
                    C1 = c1 == 0 ? 1 : c1 + (fc1 ? 0 : x.DesvioC),
                    F2 = f2 == 0 ? Hoja.MaxFila : f2 + (ff2 ? 0 : x.DesvioF),
                    C2 = c2 == 0 ? Hoja.MaxCol : c2 + (fc2 ? 0 : x.DesvioC)
                };
                return a;
            };
        }

        private static object De(Celda c, Contexto x)
        {
            switch (c.Tipo)
            {
                case Tipo.Numero: return c.Valor;
                case Tipo.Logico: return c.Valor != 0;
                case Tipo.Error: return Fallo.Valor;
                case Tipo.Vacia: return null;
                default: return x.Texto(c);
            }
        }

        /// <summary>Un solo valor: de un área se toma su primera celda.</summary>
        private static object Uno(object o, Contexto x)
        {
            var a = o as Area;
            return a == null ? o : De(x.Celda(a.F1, a.C1), x);
        }

        private static IEnumerable<object> Valores(object o, Contexto x)
        {
            var a = o as Area;
            if (a == null) { yield return o; yield break; }
            int i = 0, j = x.Filas.Count;
            while (i < j)
            {
                int m = (i + j) >> 1;
                if (x.Filas[m].N < a.F1) i = m + 1; else j = m;
            }
            for (; i < x.Filas.Count && x.Filas[i].N <= a.F2; i++)
                foreach (Celda c in x.Filas[i].Celdas)
                    if (c.Col >= a.C1 && c.Col <= a.C2 && c.Tipo != Tipo.Vacia)
                        yield return De(c, x);
        }

        private static bool Numero(object o, out double d)
        {
            d = 0;
            if (o == null) return true;
            if (o is double) { d = (double)o; return true; }
            if (o is bool) { d = (bool)o ? 1 : 0; return true; }
            var s = o as string;
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out d);
        }

        private static string Cadena(object o)
        {
            if (o == null) return "";
            if (o is bool) return (bool)o ? "TRUE" : "FALSE";
            if (o is double) return ((double)o).ToString("G15", CultureInfo.CurrentCulture);
            return o as string ?? "";
        }

        public static bool Cierto(object o)
        {
            return o is bool ? (bool)o : o is double && (double)o != 0;
        }

        /// <summary>Como ordena Excel: números, luego textos, luego lógicos. Una vacía vale como el otro lado.</summary>
        public static int Comparar(object a, object b)
        {
            if (a == null) a = b is string ? "" : b is bool ? (object)false : 0.0;
            if (b == null) b = a is string ? "" : a is bool ? (object)false : 0.0;
            int ca = a is double ? 0 : a is string ? 1 : 2, cb = b is double ? 0 : b is string ? 1 : 2;
            if (ca != cb) return ca.CompareTo(cb);
            if (ca == 0) return ((double)a).CompareTo((double)b);
            if (ca == 1) return string.Compare((string)a, (string)b, StringComparison.CurrentCultureIgnoreCase);
            return ((bool)a).CompareTo((bool)b);
        }

        private static object Operar(string op, object a, object b)
        {
            if (a is Fallo || b is Fallo) return Fallo.Valor;
            switch (op)
            {
                case "=": return Comparar(a, b) == 0;
                case "<>": return Comparar(a, b) != 0;
                case "<": return Comparar(a, b) < 0;
                case ">": return Comparar(a, b) > 0;
                case "<=": return Comparar(a, b) <= 0;
                case ">=": return Comparar(a, b) >= 0;
                case "&": return Cadena(a) + Cadena(b);
            }
            double p, q;
            if (!Numero(a, out p) || !Numero(b, out q)) return Fallo.Valor;
            switch (op)
            {
                case "+": return p + q;
                case "-": return p - q;
                case "*": return p * q;
                case "/": return q == 0 ? (object)Fallo.Valor : p / q;
                default: return Math.Pow(p, q);
            }
        }

        private static Nodo Funcion(string nombre, Nodo[] a)
        {
            Func<Contexto, int, object> v = (x, i) => i < a.Length ? Uno(a[i](x), x) : null;
            Func<Contexto, int, double> n = (x, i) => { double d; Numero(v(x, i), out d); return d; };
            Func<Contexto, int, string> s = (x, i) => Cadena(v(x, i));
            Func<Contexto, DateTime> fecha = x =>
            {
                DateTime t;
                return Formato.AFecha(n(x, 0), x.Desde1904, out t) ? t : DateTime.MinValue;
            };
            Func<DateTime, Contexto, object> serie = (t, x) => (object)(t.ToOADate() - (x.Desde1904 ? 1462 : 0));
            int minimo = nombre == "TODAY" || nombre == "NOW" || nombre == "ROW" || nombre == "COLUMN" || nombre == "TRUE" || nombre == "FALSE" ? 0 : 1;
            if (a.Length < minimo) throw new NotSupportedException();
            switch (nombre)
            {
                case "TRUE": return x => true;
                case "FALSE": return x => false;
                case "AND": return x => a.SelectMany(q => Valores(q(x), x)).All(Cierto);
                case "OR": return x => a.SelectMany(q => Valores(q(x), x)).Any(Cierto);
                case "NOT": return x => !Cierto(v(x, 0));
                case "IF": return x => Cierto(v(x, 0)) ? v(x, 1) : a.Length > 2 ? v(x, 2) : false;
                case "IFERROR": return x => { object o = v(x, 0); return o is Fallo ? v(x, 1) : o; };
                case "ISERROR": return x => v(x, 0) is Fallo;
                case "ISBLANK": return x => v(x, 0) == null;
                case "ISNUMBER": return x => v(x, 0) is double;
                case "ISTEXT": return x => v(x, 0) is string;
                case "ISEVEN": return x => Math.Floor(Math.Abs(n(x, 0))) % 2 == 0;
                case "ISODD": return x => Math.Floor(Math.Abs(n(x, 0))) % 2 == 1;
                case "ROW": return x => { var r = a.Length > 0 ? a[0](x) as Area : null; return (double)(r == null ? x.Fila : r.F1); };
                case "COLUMN": return x => { var r = a.Length > 0 ? a[0](x) as Area : null; return (double)(r == null ? x.Col : r.C1); };
                case "MOD": return x => { double d = n(x, 1); return d == 0 ? (object)Fallo.Valor : n(x, 0) - d * Math.Floor(n(x, 0) / d); };
                case "INT": return x => Math.Floor(n(x, 0));
                case "ABS": return x => Math.Abs(n(x, 0));
                case "ROUND": return x => Math.Round(n(x, 0), Math.Max(0, Math.Min(15, (int)n(x, 1))), MidpointRounding.AwayFromZero);
                case "ROUNDDOWN": return x => { double k = Math.Pow(10, n(x, 1)); return Math.Truncate(n(x, 0) * k) / k; };
                case "ROUNDUP": return x => { double k = Math.Pow(10, n(x, 1)), d = n(x, 0) * k; return Math.Sign(d) * Math.Ceiling(Math.Abs(d)) / k; };
                case "TODAY": return x => serie(DateTime.Today, x);
                case "NOW": return x => serie(DateTime.Now, x);
                case "DATE": return x => serie(new DateTime((int)Math.Max(1900, Math.Min(9999, n(x, 0))), 1, 1).AddMonths((int)n(x, 1) - 1).AddDays((int)n(x, 2) - 1), x);
                case "YEAR": return x => (double)fecha(x).Year;
                case "MONTH": return x => (double)fecha(x).Month;
                case "DAY": return x => (double)fecha(x).Day;
                case "WEEKDAY": return x =>
                {
                    int dia = (int)fecha(x).DayOfWeek, tipo = a.Length > 1 ? (int)n(x, 1) : 1;
                    return (double)(tipo == 2 ? (dia + 6) % 7 + 1 : tipo == 3 ? (dia + 6) % 7 : dia + 1);
                };
                case "LEN": return x => (double)s(x, 0).Length;
                case "TRIM": return x => Regex.Replace(s(x, 0).Trim(' '), " +", " ");
                case "UPPER": return x => s(x, 0).ToUpper();
                case "LOWER": return x => s(x, 0).ToLower();
                case "LEFT": return x => { string t = s(x, 0); return t.Substring(0, Math.Max(0, Math.Min(t.Length, a.Length > 1 ? (int)n(x, 1) : 1))); };
                case "RIGHT": return x => { string t = s(x, 0); int k = Math.Max(0, Math.Min(t.Length, a.Length > 1 ? (int)n(x, 1) : 1)); return t.Substring(t.Length - k); };
                case "MID": return x =>
                {
                    string t = s(x, 0);
                    int de = Math.Max(0, (int)n(x, 1) - 1);
                    return de >= t.Length ? "" : t.Substring(de, Math.Max(0, Math.Min(t.Length - de, (int)n(x, 2))));
                };
                case "SEARCH":
                case "FIND": return x =>
                {
                    int de = a.Length > 2 ? (int)n(x, 2) - 1 : 0;
                    string donde = s(x, 1);
                    if (de < 0 || de > donde.Length) return Fallo.Valor;
                    int k = donde.IndexOf(s(x, 0), de, nombre == "FIND" ? StringComparison.CurrentCulture : StringComparison.CurrentCultureIgnoreCase);
                    return k < 0 ? (object)Fallo.Valor : k + 1.0;
                };
                case "SUM":
                case "AVERAGE":
                case "MIN":
                case "MAX":
                case "COUNT":
                case "COUNTA": return x => Resumir(nombre, a, x);
                case "COUNTIF": return x => Contar(x, a);
                case "COUNTIFS": return x => ContarVarios(x, a);
                default: throw new NotSupportedException();
            }
        }

        private static object Resumir(string nombre, Nodo[] a, Contexto x)
        {
            object[] args = a.Select(q => q(x)).ToArray();
            string clave = args.All(o => o is Area) ? nombre + string.Join(";", args.Select(o => ((Area)o).Clave)) : null;
            object hecho;
            if (clave != null && x.Hecho.TryGetValue(clave, out hecho))
                return hecho;
            var todos = args.SelectMany(o => Valores(o, x)).ToList();
            var numeros = todos.OfType<double>().ToList();
            object r = nombre == "SUM" ? numeros.Sum()
                : nombre == "COUNT" ? numeros.Count
                : nombre == "COUNTA" ? todos.Count(o => o != null)
                : numeros.Count == 0 ? (nombre == "AVERAGE" ? (object)Fallo.Valor : 0.0)
                : nombre == "AVERAGE" ? numeros.Average() : nombre == "MIN" ? numeros.Min() : (object)numeros.Max();
            if (r is int) r = (double)(int)r;
            if (clave != null) x.Hecho[clave] = r;
            return r;
        }

        /// <summary>El criterio de CONTAR.SI: «&gt;=5», «&lt;&gt;x», «abc*»…</summary>
        private static Func<object, bool> Criterio(object c)
        {
            if (!(c is string))
                return o => o != null && Comparar(o, c ?? 0.0) == 0;
            string s = (string)c, op = "=";
            Match m = Regex.Match(s, "^(<>|<=|>=|<|>|=)");
            if (m.Success) { op = m.Value; s = s.Substring(m.Length); }
            double d;
            object valor = double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out d) ? (object)d : s;
            if ((op == "=" || op == "<>") && valor is string && s.IndexOfAny(new[] { '*', '?' }) >= 0)
            {
                var r = new Regex("^" + Regex.Escape(s).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                return o => (o is string && r.IsMatch((string)o)) == (op == "=");
            }
            return o =>
            {
                if (op == "=") return s.Length == 0 ? o == null || "".Equals(o) : o != null && Comparar(o, valor) == 0;
                if (op == "<>") return s.Length == 0 ? o != null : o == null || Comparar(o, valor) != 0;
                if (o == null || (o is double) != (valor is double)) return false;
                int k = Comparar(o, valor);
                return op == "<" ? k < 0 : op == ">" ? k > 0 : op == "<=" ? k <= 0 : k >= 0;
            };
        }

        private static object Contar(Contexto x, Nodo[] a)
        {
            if (a.Length != 2) return Fallo.Valor;
            var area = a[0](x) as Area;
            if (area == null) return Fallo.Valor;
            object c = Uno(a[1](x), x);
            var texto = c as string;
            bool sencillo = c is double || (texto != null && texto.Length > 0 && texto.IndexOfAny(new[] { '*', '?', '<', '>', '=' }) < 0);
            if (!sencillo)
                return (double)Valores(area, x).Count(Criterio(c));
            // Lo normal (buscar repetidos): se cuenta una vez todo el rango.
            object hecho;
            string clave = "veces" + area.Clave;
            if (!x.Hecho.TryGetValue(clave, out hecho))
            {
                var t = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
                foreach (object o in Valores(area, x))
                {
                    int k;
                    string s = Cadena(o);
                    t.TryGetValue(s, out k);
                    t[s] = k + 1;
                }
                x.Hecho[clave] = hecho = t;
            }
            int veces;
            return (double)(((Dictionary<string, int>)hecho).TryGetValue(Cadena(c), out veces) ? veces : 0);
        }

        private static object ContarVarios(Contexto x, Nodo[] a)
        {
            if (a.Length < 2 || a.Length % 2 != 0) return Fallo.Valor;
            var areas = new List<Area>();
            var criterios = new List<Func<object, bool>>();
            for (int i = 0; i < a.Length; i += 2)
            {
                var r = a[i](x) as Area;
                if (r == null) return Fallo.Valor;
                areas.Add(r);
                criterios.Add(Criterio(Uno(a[i + 1](x), x)));
            }
            Area p = areas[0];
            int ultima = x.Filas.Count == 0 ? 0 : x.Filas[x.Filas.Count - 1].N;
            int filas = Math.Min(p.F2, ultima) - p.F1 + 1, cols = p.C2 - p.C1 + 1, total = 0;
            if ((long)filas * cols > 20000) return Fallo.Valor;
            for (int f = 0; f < filas; f++)
                for (int c = 0; c < cols; c++)
                {
                    bool si = true;
                    for (int k = 0; k < areas.Count && si; k++)
                        si = criterios[k](De(x.Celda(areas[k].F1 + f, areas[k].C1 + c), x));
                    if (si) total++;
                }
            return (double)total;
        }
    }
}
