using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.OfficeFluido
{
    internal static class Nativo
    {
        private const string Dll = "office_quicklook.dll";

        static Nativo()
        {
            // Se carga por su ruta completa; después DllImport la encuentra por el nombre.
            string carpeta = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            if (LoadLibrary(Path.Combine(carpeta, Dll)) == IntPtr.Zero)
                throw new Win32Exception();
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string ruta);

        [DllImport(Dll, CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr cota_abrir(string ruta, UIntPtr nr, byte[] clave, UIntPtr nc, out uint estado);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void cota_cerrar(IntPtr d);

        /// <summary>Carga las fuentes del sistema; solo cuesta la primera vez.</summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void office_preparar();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cota_paginas(IntPtr d);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cota_tam(IntPtr d, uint n, [Out] double[] tam);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cota_texto(IntPtr d, uint n, [Out] uint[] letras, [Out] float[] cajas, uint capacidad);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint cota_pintar(IntPtr d, uint n, double zoom, uint x, uint y, uint w, uint h,
            [Out] byte[] destino, uint miniatura);
    }

    internal enum Apertura : uint
    {
        Bien = 0,
        PideClave = 1,
        Error = 2,
    }

    /// <summary>
    /// Un documento abierto en el motor. Lo comparten varios hilos: se cierra cuando lo suelta el último.
    /// </summary>
    internal sealed class Documento
    {
        /// <summary>El motor es recursivo: con la pila normal de .NET (1 MB) un PDF raro la agotaría.</summary>
        private const int Pila = 64 << 20;

        private readonly IntPtr _d;
        private int _usos = 1;

        public readonly int Paginas;

        private Documento(IntPtr d)
        {
            _d = d;
            Paginas = (int)Nativo.cota_paginas(d);
        }

        public static Apertura Abrir(string ruta, string clave, out Documento doc)
        {
            Documento hallado = null;
            var estado = Apertura.Error;
            Exception error = null;
            Thread hilo = Hilo("abrir", ThreadPriority.Normal, () =>
            {
                try
                {
                    // Los PDF antiguos cifran con Latin-1 y los de AES-256 con UTF-8.
                    foreach (Encoding cod in new[] { Encoding.UTF8, Encoding.GetEncoding(28591) })
                    {
                        byte[] c = cod.GetBytes(clave ?? "");
                        uint e;
                        IntPtr d = Nativo.cota_abrir(ruta, (UIntPtr)(uint)ruta.Length, c, (UIntPtr)(uint)c.Length, out e);
                        estado = (Apertura)e;
                        if (d != IntPtr.Zero)
                            hallado = new Documento(d);
                        if (estado != Apertura.PideClave || c.Length == 0)
                            break;
                    }
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });
            hilo.Join();
            if (error != null)
                throw new InvalidOperationException("Office fluido: " + error.Message, error);
            doc = hallado;
            return estado;
        }

        public static Thread Hilo(string nombre, ThreadPriority prioridad, ThreadStart tarea)
        {
            var h = new Thread(tarea, Pila) { IsBackground = true, Name = "OfficeFluido." + nombre, Priority = prioridad };
            h.Start();
            return h;
        }

        public Documento Tomar()
        {
            Interlocked.Increment(ref _usos);
            return this;
        }

        public void Soltar()
        {
            if (Interlocked.Decrement(ref _usos) == 0)
                Nativo.cota_cerrar(_d);
        }

        /// <summary>Tamaño de la hoja en puntos. Una hoja ilegible se trata como un A4.</summary>
        public Size Tam(int n)
        {
            var t = new double[2];
            if (Nativo.cota_tam(_d, (uint)n, t) == 0 || !(t[0] >= 1) || !(t[1] >= 1))
                return new Size(595, 842);
            return new Size(t[0], t[1]);
        }

        /// <summary>Las letras de la hoja. Como el motor es recursivo, se llama desde un hilo de Hilo().</summary>
        public TextoHoja Texto(int n)
        {
            uint total = Nativo.cota_texto(_d, (uint)n, null, null, 0);
            if (total == 0 || total > 2000000)
                return TextoHoja.Vacio;
            var letras = new uint[total * 2];
            var cajas = new float[total * 6];
            return Nativo.cota_texto(_d, (uint)n, letras, cajas, total) == total ? new TextoHoja(letras, cajas) : TextoHoja.Vacio;
        }

        /// <summary>Pinta un trozo de la hoja (en píxeles, a z píxeles por punto); null si el motor falla.</summary>
        public BitmapSource Pintar(int n, double z, int x, int y, int w, int h, double ppp, bool miniatura)
        {
            var datos = new byte[checked(w * h * 4)];
            if (Nativo.cota_pintar(_d, (uint)n, z, (uint)x, (uint)y, (uint)w, (uint)h, datos, miniatura ? 1u : 0u) == 0)
                return null;
            BitmapSource b = BitmapSource.Create(w, h, ppp, ppp, PixelFormats.Bgr32, null, datos, w * 4);
            b.Freeze();
            return b;
        }
    }
}
