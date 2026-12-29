using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using QuickLook.Common.Plugin;

[assembly: AssemblyTitle("QuickLook.Plugin.OfficeFluido")]
[assembly: AssemblyDescription("Vista previa de Word (F-Office), PowerPoint (office2pdf) y Excel")]
[assembly: AssemblyVersion("0.5.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.6.2")]

namespace QuickLook.Plugin.OfficeFluido
{
    internal static class Textos
    {
        private static readonly bool Es = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";

        public static readonly string HojaIlegible = Es ? "Esta hoja no se puede dibujar" : "This page cannot be drawn";
        public static readonly string Rueda = Es ? "Rueda del ratón" : "Mouse wheel";
        public static readonly string RuedaZoom = "Zoom";
        public static readonly string RuedaHojas = Es ? "Hojas" : "Pages";
        public static readonly string RuedaZoomAyuda = Es ? "La rueda amplía y reduce (con Ctrl, recorre las hojas)" : "The wheel zooms (with Ctrl, it scrolls)";
        public static readonly string RuedaHojasAyuda = Es ? "La rueda recorre las hojas (con Ctrl, amplía y reduce)" : "The wheel scrolls (with Ctrl, it zooms)";
        public static readonly string EscalaAyuda = Es ? "Volver al 100 % (Ctrl + rueda amplía y reduce)" : "Back to 100% (Ctrl + wheel zooms)";
        public static readonly string Verdadero = Es ? "VERDADERO" : "TRUE";
        public static readonly string Falso = Es ? "FALSO" : "FALSE";
        public static readonly string Grafico = Es ? "Gráfico" : "Chart";
        public static readonly string Imagen = Es ? "Imagen" : "Picture";
    }

    /// <summary>Un documento que se abre en otro hilo. Si se abandona antes de acabar, se suelta solo.</summary>
    internal sealed class Carga<T> where T : class
    {
        private readonly ManualResetEventSlim _fin = new ManualResetEventSlim();
        private readonly Action<T> _soltar;
        private T _doc;
        private Action _aviso;
        private bool _acabado, _abandonado;

        /// <summary>«abrir» falla, o devuelve null, si no puede con el documento.</summary>
        public Carga(Func<T> abrir, Action<T> soltar)
        {
            _soltar = soltar;
            Documento.Hilo("cargar", ThreadPriority.Normal, () =>
            {
                T doc = null;
                try
                {
                    doc = abrir();
                }
                catch (Exception)
                {
                    // Sin documento: lo abre el visor de respaldo.
                }
                Action aviso;
                lock (_fin)
                {
                    _acabado = true;
                    if (_abandonado && doc != null)
                        _soltar(doc);
                    else
                        _doc = doc;
                    aviso = _aviso;
                }
                _fin.Set();
                if (aviso != null)
                    aviso();
            });
        }

        public bool Esperar(int ms)
        {
            return _fin.Wait(ms);
        }

        /// <summary>El documento, o null si no se ha podido abrir. Pasa a ser de quien lo recoge.</summary>
        public T Recoger()
        {
            lock (_fin)
            {
                T d = _doc;
                _doc = null;
                return d;
            }
        }

        /// <summary>Llama a «aviso» al acabar, desde cualquier hilo; ya mismo si había acabado.</summary>
        public void AlAcabar(Action aviso)
        {
            lock (_fin)
            {
                if (!_acabado)
                {
                    _aviso = aviso;
                    return;
                }
            }
            aviso();
        }

        public void Abandonar()
        {
            lock (_fin)
            {
                _abandonado = true;
                _aviso = null;
                if (_doc != null)
                    _soltar(_doc);
                _doc = null;
            }
        }
    }

    public sealed class Plugin : IViewer
    {
        /// <summary>Lo que se espera antes de enseñar la ventana, para darle ya la forma de la hoja.</summary>
        private const int Espera = 700;

        private static readonly string[] Word = { ".docx", ".docm", ".dotx", ".dotm", ".doc" };
        private static readonly string[] PowerPoint = { ".pptx", ".pptm", ".ppsx", ".ppsm", ".potx", ".potm" };
        private static readonly string[] Excel = { ".xlsx", ".xlsm", ".xltx", ".xltm" };

        private Carga<Documento> _carga;
        private Documento _doc;
        private Visor _visor;
        private Carga<Libro> _cargaLibro;
        private Libro _libro;
        private VisorLibro _visorLibro;
        private ContextObject _context;
        private string _nombre;
        /// <summary>El visor de Office que ya hubiera, para lo que no sepamos abrir.</summary>
        private IViewer _respaldo;

        /// <summary>Por delante de los demás visores de Office.</summary>
        public int Priority { get { return 10; } }

        public void Init()
        {
            if (!Environment.Is64BitProcess)
                return;
            Documento.Hilo("fuentes", ThreadPriority.BelowNormal, () =>
            {
                try
                {
                    Nativo.office_preparar();
                }
                catch (Exception)
                {
                    // Se volverá a intentar, y a avisar, al abrir un documento.
                }
            });
        }

        private static bool Es(string[] extensiones, string path)
        {
            return extensiones.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
        }

        public bool CanHandle(string path)
        {
            return Environment.Is64BitProcess
                && (Es(Word, path) || Es(Excel, path) || Es(PowerPoint, path))
                && !Path.GetFileName(path).StartsWith("~$", StringComparison.Ordinal) // bloqueos de Office
                && File.Exists(path);
        }

        private static Documento AbrirPaginado(string path)
        {
            Documento doc;
            string copia = AjusteWord.Copia(path);
            try
            {
                Documento.Abrir(copia ?? path, null, out doc);
            }
            finally
            {
                AjusteWord.Borrar(copia);
            }
            return doc;
        }

        /// <summary>El libro, cuando ya hay qué enseñar de la hoja activa.</summary>
        private static Libro AbrirExcel(string path)
        {
            Libro l = Libro.Abrir(path);
            Hoja h = l.Hojas[l.Activa];
            h.Lista.Wait();
            if (!h.Fallida)
                return l;
            l.Cerrar();
            return null;
        }

        public void Prepare(string path, ContextObject context)
        {
            _context = context;
            _nombre = Path.GetFileName(path);

            if (Es(Excel, path))
            {
                context.SetPreferredSizeFit(new Size(1400, 900), 0.85);
                _cargaLibro = new Carga<Libro>(() => AbrirExcel(path), l => l.Cerrar());
                if (_cargaLibro.Esperar(Espera))
                {
                    _libro = _cargaLibro.Recoger();
                    if (_libro == null)
                        AlRespaldo(path);
                }
                return;
            }

            _carga = new Carga<Documento>(() => AbrirPaginado(path), d => d.Soltar());
            // Lo que se supone hasta saber el tamaño: un A4 de pie, o una diapositiva apaisada.
            bool laminas = Es(PowerPoint, path);
            double w = laminas ? 960 : 595, h = laminas ? 540 : 842;
            bool varias = true;
            if (_carga.Esperar(Espera))
            {
                _doc = _carga.Recoger();
                if (_doc == null)
                {
                    AlRespaldo(path);
                    return;
                }
                w = h = 0;
                for (int i = 0; i < Math.Min(5, _doc.Paginas); i++)
                {
                    Size t = _doc.Tam(i);
                    w = Math.Max(w, t.Width);
                    h = Math.Max(h, t.Height);
                }
                varias = _doc.Paginas > 1;
            }
            // Tan grande como quepa en la pantalla, con la forma de la hoja.
            context.SetPreferredSizeFit(new Size(w * 10, h * 10), 0.9);
            if (varias)
                context.SetPreferredSizeFit(
                    new Size(context.PreferredSize.Width + Visor.AnchoMiniaturas, context.PreferredSize.Height), 0.9);
        }

        public void View(string path, ContextObject context)
        {
            if (_respaldo != null)
            {
                _respaldo.View(path, context);
                return;
            }
            if (_doc != null || _libro != null)
            {
                Mostrar();
                return;
            }
            context.Title = _nombre;
            if (_cargaLibro != null)
            {
                Carga<Libro> c = _cargaLibro;
                AlAcabar(c, path, () => _cargaLibro == c, () => _libro = c.Recoger());
            }
            else
            {
                Carga<Documento> c = _carga;
                AlAcabar(c, path, () => _carga == c, () => _doc = c.Recoger());
            }
        }

        private void AlAcabar<T>(Carga<T> carga, string path, Func<bool> vigente, Action recoger) where T : class
        {
            Dispatcher d = Dispatcher.CurrentDispatcher;
            carga.AlAcabar(() => d.BeginInvoke(new Action(() =>
            {
                if (!vigente())
                    return; // ya se ha cerrado
                recoger();
                if (_doc != null || _libro != null)
                    Mostrar();
                else
                    PasarAlRespaldo(path);
            })));
        }

        public void Cleanup()
        {
            if (_respaldo != null)
                _respaldo.Cleanup();
            if (_visor != null)
                _visor.Cerrar();
            if (_doc != null)
                _doc.Soltar();
            if (_carga != null)
                _carga.Abandonar();
            if (_visorLibro != null)
                _visorLibro.Cerrar();
            if (_libro != null)
                _libro.Cerrar();
            if (_cargaLibro != null)
                _cargaLibro.Abandonar();
            _respaldo = null;
            _visor = null;
            _doc = null;
            _carga = null;
            _visorLibro = null;
            _libro = null;
            _cargaLibro = null;
            _context = null;
        }

        private void Mostrar()
        {
            if (_libro != null)
            {
                _visorLibro = new VisorLibro(_libro);
                _context.ViewerContent = _visorLibro;
                _context.Title = _nombre;
                _context.IsBusy = false;
                return;
            }
            _visor = new Visor(_doc);
            _visor.HojaCambiada += PonerTitulo;
            _visor.Lista += () =>
            {
                if (_context != null)
                    _context.IsBusy = false;
            };
            _context.ViewerContent = _visor;
            PonerTitulo();
        }

        private void PonerTitulo()
        {
            if (_context != null)
                _context.Title = _visor.Paginas > 1
                    ? string.Format("{0} / {1}: {2}", _visor.Actual + 1, _visor.Paginas, _nombre)
                    : _nombre;
        }

        private void AlRespaldo(string path)
        {
            _respaldo = Respaldo(path);
            if (_respaldo == null)
                throw new InvalidDataException("No se puede abrir " + _nombre);
            _respaldo.Prepare(path, _context);
        }

        /// <summary>El motor ha fallado con la ventana ya abierta.</summary>
        private void PasarAlRespaldo(string path)
        {
            try
            {
                AlRespaldo(path);
                _respaldo.View(path, _context);
            }
            catch (Exception ex)
            {
                var texto = new System.Windows.Controls.TextBlock
                {
                    Text = ex.Message,
                    TextWrapping = TextWrapping.Wrap,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(24)
                };
                texto.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "WindowTextForeground");
                _context.ViewerContent = texto;
                _context.IsBusy = false;
            }
        }

        private static IViewer Respaldo(string path)
        {
            // Puede haber dos: el que trae QuickLook y uno instalado aparte, que va por delante (mayor prioridad).
            return AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => string.Equals(a.GetName().Name, "QuickLook.Plugin.OfficeViewer", StringComparison.OrdinalIgnoreCase))
                .Select(Crear)
                .Where(v => v != null && Admite(v, path))
                .OrderByDescending(v => v.Priority)
                .FirstOrDefault();
        }

        private static IViewer Crear(Assembly a)
        {
            try
            {
                Type tipo = a.GetExportedTypes().FirstOrDefault(t => t.IsClass && !t.IsAbstract && typeof(IViewer).IsAssignableFrom(t));
                return tipo == null ? null : (IViewer)Activator.CreateInstance(tipo);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool Admite(IViewer v, string path)
        {
            try
            {
                return v.CanHandle(path);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
