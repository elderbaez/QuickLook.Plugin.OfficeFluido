using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using System.Xml.Linq;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>Lo que un formato condicional pinta, aparte del retoque.</summary>
    internal struct Adorno
    {
        public Color? Escala;
        /// <summary>Barra de datos: de A a B, de 0 a 1 del ancho de la celda. Sin barra, B = A.</summary>
        public double A, B;
        public Color Barra;
        public string Icono;
        public Color TintaIcono;
        public bool OcultarValor;
    }

    /// <summary>Una regla de formato condicional. Sus fórmulas las resuelve Formula.</summary>
    internal sealed class Regla
    {
        private struct Punto { public string Tipo; public string Valor; public Color Tinta; public double V; public bool Mayor; }

        public int Prioridad;
        public bool Parar;
        public Retoque Retoque;
        private string _tipo, _op, _texto, _iconos;
        private string[] _formulas;
        private List<Rango> _rangos;
        private int _puesto;
        private bool _porcentaje, _abajo, _encima, _igual, _ocultar, _invertir;
        private Punto[] _puntos = { };
        private Color _barra;
        private double _corte, _min, _max;
        private Dictionary<string, int> _veces;
        private Libro _libro;
        private Formula.Nodo[] _nodos;
        private Formula.Contexto _contexto;
        private int _f0, _c0;

        public static void Leer(XElement cf, Estilos est, List<Regla> salida)
        {
            var rangos = (cf.Atr("sqref") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Rango.Leer).Where(r => r != null).Select(r => r.Value).ToList();
            if (rangos.Count == 0)
                return;
            foreach (XElement e in cf.Hijos("cfRule"))
            {
                int dxf = (int)e.Num("dxfId", -1);
                var r = new Regla
                {
                    _rangos = rangos,
                    _tipo = e.Atr("type") ?? "",
                    _op = e.Atr("operator"),
                    _texto = e.Atr("text"),
                    _formulas = e.Hijos("formula").Select(f => f.Value).ToArray(),
                    _puesto = (int)e.Num("rank", 10),
                    _porcentaje = e.Si("percent", false),
                    _abajo = e.Si("bottom", false),
                    _encima = e.Si("aboveAverage", true),
                    _igual = e.Si("equalAverage", false),
                    Prioridad = (int)e.Num("priority", 0),
                    Parar = e.Si("stopIfTrue", false),
                    Retoque = dxf >= 0 && dxf < est.Retoques.Length ? est.Retoques[dxf] : null
                };
                XElement d = e.Hijo("colorScale") ?? e.Hijo("dataBar") ?? e.Hijo("iconSet");
                if (d != null)
                {
                    Color[] tintas = d.Hijos("color").Select(c => est.Paleta.Leer(c) ?? Colors.White).ToArray();
                    r._puntos = d.Hijos("cfvo").Select((c, i) => new Punto
                    {
                        Tipo = c.Atr("type"), Valor = c.Atr("val"), Mayor = !c.Si("gte", true),
                        Tinta = i < tintas.Length ? tintas[i] : Colors.White
                    }).ToArray();
                    if (tintas.Length > 0) r._barra = tintas[0];
                    r._ocultar = !d.Si("showValue", true);
                    r._invertir = d.Si("reverse", false);
                    r._iconos = d.Atr("iconSet") ?? "3TrafficLights1";
                }
                salida.Add(r);
            }
        }

        private bool Tiene(int f, int c)
        {
            foreach (Rango r in _rangos)
                if (r.Tiene(f, c)) return true;
            return false;
        }

        /// <summary>Saca de los datos lo que la regla necesita saber del conjunto.</summary>
        public void Preparar(Libro libro, List<Fila> filas)
        {
            _libro = libro;
            _f0 = _rangos.Min(r => r.F1);
            _c0 = _rangos.Min(r => r.C1);
            _nodos = _formulas.Select(Formula.Compilar).ToArray();
            _contexto = new Formula.Contexto { Filas = filas, Desde1904 = libro.Desde1904, Texto = c => libro.Texto(c).ToString() };
            bool numeros = _puntos.Length > 0 || _tipo == "top10" || _tipo == "aboveAverage";
            bool textos = _tipo == "duplicateValues" || _tipo == "uniqueValues";
            if (!numeros && !textos)
                return;
            var v = new List<double>();
            if (textos) _veces = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
            foreach (Fila f in filas)
                foreach (Celda c in f.Celdas)
                {
                    if (c.Tipo == Tipo.Vacia || !Tiene(f.N, c.Col)) continue;
                    if (numeros && c.Tipo == Tipo.Numero) v.Add(c.Valor);
                    if (textos)
                    {
                        string k = Clave(c);
                        int n;
                        _veces.TryGetValue(k, out n);
                        _veces[k] = n + 1;
                    }
                }
            if (!numeros || v.Count == 0)
                return;
            v.Sort();
            _min = v[0];
            _max = v[v.Count - 1];
            if (_tipo == "top10")
            {
                int n = Math.Max(1, Math.Min(v.Count, _porcentaje ? (int)(v.Count * _puesto / 100.0) : _puesto));
                _corte = _abajo ? v[n - 1] : v[v.Count - n];
            }
            else if (_tipo == "aboveAverage")
                _corte = v.Average();
            for (int i = 0; i < _puntos.Length; i++)
            {
                double x;
                double.TryParse(_puntos[i].Valor, NumberStyles.Float, CultureInfo.InvariantCulture, out x);
                switch (_puntos[i].Tipo)
                {
                    case "min": x = _min; break;
                    case "max": x = _max; break;
                    case "percent": x = _min + (_max - _min) * x / 100; break;
                    case "percentile":
                        double q = Math.Max(0, Math.Min(1, x / 100)) * (v.Count - 1);
                        int a = (int)q;
                        x = v[a] + (a + 1 < v.Count ? (v[a + 1] - v[a]) * (q - a) : 0);
                        break;
                }
                _puntos[i].V = x;
            }
        }

        private string Clave(Celda c)
        {
            return c.Tipo == Tipo.Numero ? c.Valor.ToString("R", CultureInfo.InvariantCulture)
                : c.Tipo == Tipo.Logico ? "\u0001" + c.Valor : "\u0002" + _libro.Texto(c);
        }

        /// <summary>True si la regla se cumple en esa celda.</summary>
        public bool Aplicar(int f, int col, Celda c, Func<int, int, Celda> otra, ref Adorno a)
        {
            if (_libro == null || !Tiene(f, col))
                return false;
            bool num = c.Tipo == Tipo.Numero, hay = c.Tipo != Tipo.Vacia;
            string t;
            switch (_tipo)
            {
                case "cellIs":
                    return Comparar(f, col, c, otra);
                case "expression":
                case "timePeriod":
                    object o;
                    return Resolver(0, f, col, otra, out o) && Formula.Cierto(o);
                case "top10":
                    return num && (_abajo ? c.Valor <= _corte : c.Valor >= _corte);
                case "aboveAverage":
                    return num && (_encima ? c.Valor > _corte : c.Valor < _corte || (_igual && c.Valor == _corte));
                case "duplicateValues":
                case "uniqueValues":
                    int n;
                    return hay && _veces != null && _veces.TryGetValue(Clave(c), out n) && (n > 1) == (_tipo == "duplicateValues");
                case "containsText":
                    t = Cadena(c);
                    return _texto != null && t.IndexOf(_texto, StringComparison.CurrentCultureIgnoreCase) >= 0;
                case "notContainsText":
                    t = Cadena(c);
                    return _texto != null && t.IndexOf(_texto, StringComparison.CurrentCultureIgnoreCase) < 0;
                case "beginsWith":
                    return _texto != null && Cadena(c).StartsWith(_texto, StringComparison.CurrentCultureIgnoreCase);
                case "endsWith":
                    return _texto != null && Cadena(c).EndsWith(_texto, StringComparison.CurrentCultureIgnoreCase);
                case "containsBlanks": return Cadena(c).Trim().Length == 0;
                case "notContainsBlanks": return Cadena(c).Trim().Length > 0;
                case "containsErrors": return c.Tipo == Tipo.Error;
                case "notContainsErrors": return c.Tipo != Tipo.Error;
                case "colorScale":
                    if (!num || _puntos.Length < 2) return false;
                    a.Escala = Escala(c.Valor);
                    return true;
                case "dataBar":
                    if (!num || _puntos.Length < 2) return false;
                    // Con los límites automáticos la barra nace en el cero.
                    double min = _puntos[0].Tipo == "min" ? Math.Min(0, _puntos[0].V) : _puntos[0].V;
                    double max = _puntos[1].Tipo == "max" ? Math.Max(0, _puntos[1].V) : _puntos[1].V;
                    if (max <= min) return false;
                    double cero = Math.Max(0, Math.Min(1, -min / (max - min)));
                    double x = Math.Max(0, Math.Min(1, (c.Valor - min) / (max - min)));
                    a.A = Math.Min(cero, x);
                    a.B = Math.Max(cero, x);
                    a.Barra = c.Valor < 0 && _puntos[0].Tipo == "min" ? Colors.Red : _barra;
                    a.OcultarValor = _ocultar;
                    return true;
                case "iconSet":
                    if (!num || _puntos.Length < 2) return false;
                    int i = 0;
                    for (int k = 1; k < _puntos.Length; k++)
                        if (_puntos[k].Mayor ? c.Valor > _puntos[k].V : c.Valor >= _puntos[k].V) i = k;
                    Icono(_invertir ? _puntos.Length - 1 - i : i, _puntos.Length, ref a);
                    a.OcultarValor = _ocultar;
                    return true;
                default:
                    return false;
            }
        }

        private void Icono(int i, int n, ref Adorno a)
        {
            double q = (double)i / (n - 1);
            a.TintaIcono = _iconos.EndsWith("Gray", StringComparison.Ordinal) ? Color.FromRgb(0x70, 0x70, 0x70)
                : q < 0.34 ? Color.FromRgb(0xD6, 0x3B, 0x3B) : q < 0.67 ? Color.FromRgb(0xE8, 0xA8, 0x1C) : Color.FromRgb(0x3F, 0x9C, 0x4A);
            if (_iconos.Contains("Arrow")) a.Icono = q == 0 ? "\u25BC" : q == 1 ? "\u25B2" : "\u25B6";
            else if (_iconos.Contains("Symbols")) a.Icono = q == 0 ? "\u2716" : q == 1 ? "\u2714" : "!";
            else if (_iconos.Contains("Flags")) a.Icono = "\u2691";
            else a.Icono = "\u25CF";
        }

        private Color Escala(double v)
        {
            if (v <= _puntos[0].V) return _puntos[0].Tinta;
            for (int i = 1; i < _puntos.Length; i++)
                if (v <= _puntos[i].V)
                {
                    double d = _puntos[i].V - _puntos[i - 1].V;
                    return Paleta.Mezclar(_puntos[i - 1].Tinta, _puntos[i].Tinta, d <= 0 ? 1 : (v - _puntos[i - 1].V) / d);
                }
            return _puntos[_puntos.Length - 1].Tinta;
        }

        private string Cadena(Celda c)
        {
            switch (c.Tipo)
            {
                case Tipo.Vacia: return "";
                case Tipo.Numero: return c.Valor.ToString(CultureInfo.CurrentCulture);
                case Tipo.Logico: return c.Valor != 0 ? "TRUE" : "FALSE";
                default: return _libro.Texto(c).ToString();
            }
        }

        /// <summary>El valor de la fórmula n vista desde esa celda; false si no se sabe resolver.</summary>
        private bool Resolver(int n, int f, int col, Func<int, int, Celda> otra, out object valor)
        {
            valor = null;
            if (_nodos == null || n >= _nodos.Length || _nodos[n] == null)
                return false;
            Formula.Contexto x = _contexto;
            x.Celda = otra;
            x.Fila = f;
            x.Col = col;
            x.DesvioF = f - _f0;
            x.DesvioC = col - _c0;
            try
            {
                valor = _nodos[n](x);
                var a = valor as Formula.Area;
                if (a != null)
                {
                    Celda c = otra(a.F1, a.C1);
                    valor = c.Tipo == Tipo.Numero ? c.Valor : c.Tipo == Tipo.Vacia ? null : c.Tipo == Tipo.Logico ? c.Valor != 0 : (object)Cadena(c);
                }
            }
            catch (ArgumentException)
            {
                return false; // una fecha o una posición imposible
            }
            return !(valor is Formula.Fallo);
        }

        private bool Comparar(int f, int col, Celda c, Func<int, int, Celda> otra)
        {
            object a, b = null;
            if (!Resolver(0, f, col, otra, out a))
                return false;
            bool entre = _op == "between" || _op == "notBetween";
            if (entre && !Resolver(1, f, col, otra, out b))
                return false;
            if (c.Tipo == Tipo.Error)
                return false;
            object v = c.Tipo == Tipo.Numero ? c.Valor : c.Tipo == Tipo.Vacia ? null : c.Tipo == Tipo.Logico ? c.Valor != 0 : (object)Cadena(c);
            int x = Formula.Comparar(v, a), y = entre ? Formula.Comparar(v, b) : 0;
            switch (_op)
            {
                case "lessThan": return v != null && x < 0;
                case "lessThanOrEqual": return v != null && x <= 0;
                case "equal": return x == 0;
                case "notEqual": return x != 0;
                case "greaterThanOrEqual": return x >= 0;
                case "greaterThan": return x > 0;
                case "between": return x * y <= 0;
                case "notBetween": return x * y > 0;
                default: return false;
            }
        }
    }
}
