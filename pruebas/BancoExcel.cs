// Banco de Excel. Uso:
//   BancoExcel.exe formatos <QuickLook> <dll> <formatos.txt>
//   BancoExcel.exe ver <QuickLook> <dll> <carpeta de capturas> <libro>...      (vale para cualquier visor)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuickLook.Common.Plugin;

internal static class BancoExcel
{
    private const BindingFlags Todo = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static int Main(string[] a)
    {
        string propia = Path.GetDirectoryName(a[2]);
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            // Con memoria: buscar en disco cada vez falsearía los tiempos.
            string n = new AssemblyName(e.Name).Name + ".dll";
            Assembly hallado;
            lock (Hallados)
            {
                if (Hallados.TryGetValue(n, out hallado)) return hallado;
                resueltos++;
                string f = n.EndsWith(".resources.dll") ? null : Directory.GetFiles(propia, n).FirstOrDefault() ?? Directory.GetFiles(a[1], n, SearchOption.AllDirectories).FirstOrDefault();
                return Hallados[n] = f == null ? null : Assembly.LoadFrom(f);
            }
        };
        return a[0] == "formatos" ? Formatos(a) : a[0] == "reglas" ? Reglas(a) : a[0] == "graficos" ? Graficos(a) : Ver(a);
    }

    private static readonly Dictionary<string, Assembly> Hallados = new Dictionary<string, Assembly>();
    private static int resueltos;

    private static int Formatos(string[] a)
    {
        var c = (CultureInfo)CultureInfo.CurrentCulture.Clone();
        c.NumberFormat.NumberDecimalSeparator = ".";
        c.NumberFormat.NumberGroupSeparator = ",";
        CultureInfo.DefaultThreadCurrentCulture = System.Threading.Thread.CurrentThread.CurrentCulture = c;
        Assembly dll = Assembly.LoadFrom(a[2]);
        Type libro = dll.GetType("QuickLook.Plugin.OfficeFluido.Libro", true);
        object l = libro.GetMethod("Abrir", BindingFlags.Static | BindingFlags.Public).Invoke(null, new object[] { Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(a[3])), "formatos.xlsx") });
        dynamic hoja = ((System.Collections.IList)libro.GetField("Hojas").GetValue(l))[0];
        object h = hoja;
        while (!(bool)h.GetType().GetField("Completa").GetValue(h)) System.Threading.Thread.Sleep(5);
        var pars = new object[] { false };
        var lotes = (System.Collections.IEnumerable)h.GetType().GetMethod("Recoger").Invoke(h, pars);
        object estilos = libro.GetField("Estilos").GetValue(l);
        var textos = new Dictionary<string, string>();
        foreach (System.Collections.IEnumerable lote in lotes)
            foreach (object fila in lote)
            {
                int n = (int)fila.GetType().GetField("N").GetValue(fila);
                foreach (object celda in (Array)fila.GetType().GetField("Celdas").GetValue(fila))
                {
                    Type t = celda.GetType();
                    object estilo = estilos.GetType().GetProperty("Item").GetValue(estilos, new object[] { (int)(ushort)t.GetField("Estilo").GetValue(celda) });
                    object fmt = estilo.GetType().GetField("Formato").GetValue(estilo);
                    object e = fmt.GetType().GetMethod("Numero").Invoke(fmt, new[] { t.GetField("Valor").GetValue(celda), false });
                    bool mal = (bool)e.GetType().GetField("Imposible").GetValue(e);
                    textos[n + "," + t.GetField("Col").GetValue(celda)] = mal ? "####" : (string)e.GetType().GetField("Texto").GetValue(e);
                }
            }
        int bien = 0, total = 0;
        foreach (string s in File.ReadAllLines(a[3]))
        {
            string[] p = s.Split('\t');
            string mio;
            textos.TryGetValue(p[0] + "," + p[1], out mio);
            string x = Norma(p[3]), y = Norma(mio ?? "(nada)");
            total++;
            if (x == y || (x.StartsWith("###") && y == "####")) bien++;
            else Console.WriteLine("{0}\tvalor {1}\tExcel «{2}»\tnuestro «{3}»", p[2], p[1], p[3], mio);
        }
        Console.WriteLine("Formatos: {0} de {1} iguales", bien, total);
        return 0;
    }

    // BancoExcel.exe reglas <QuickLook> <dll> <graficos.xlsx> <reglas.txt>: el color que ponen las reglas, como en Excel.
    private static int Reglas(string[] a)
    {
        Assembly dll = Assembly.LoadFrom(a[2]);
        Type libro = dll.GetType("QuickLook.Plugin.OfficeFluido.Libro", true), tipoCuadricula = dll.GetType("QuickLook.Plugin.OfficeFluido.Cuadricula", true);
        object l = libro.GetMethod("Abrir", BindingFlags.Static | BindingFlags.Public).Invoke(null, new object[] { a[3] });
        var hojas = (System.Collections.IList)libro.GetField("Hojas").GetValue(l);
        object h = hojas.Cast<object>().First(x => (string)x.GetType().GetField("Nombre").GetValue(x) == "Reglas");
        libro.GetMethod("Pedir").Invoke(l, new[] { h });
        while (!(bool)h.GetType().GetField("Completa").GetValue(h)) System.Threading.Thread.Sleep(5);
        object c = Activator.CreateInstance(tipoCuadricula, l, h);
        MethodInfo celda = tipoCuadricula.GetMethod("CeldaDe", Todo), fila = tipoCuadricula.GetMethod("FilaDe", Todo), ver = tipoCuadricula.GetMethod("Ver", Todo);
        int bien = 0, total = 0;
        foreach (string s in File.ReadAllLines(a[4]))
        {
            string[] p = s.Split('\t');
            int f = int.Parse(p[0]), col = int.Parse(p[1]);
            object q = celda.Invoke(c, new object[] { f, col });
            var args = new object[] { fila.Invoke(c, new object[] { f }), f, col, q.GetType().GetField("Tipo").GetValue(q).ToString() != "Vacia", q, null };
            object e = ver.Invoke(c, args);
            var fondo = e.GetType().GetField("Fondo").GetValue(e) as SolidColorBrush;
            object fuente = e.GetType().GetField("Fuente").GetValue(e);
            bool negrita = (bool)fuente.GetType().GetField("Negrita").GetValue(fuente);
            // Excel da el color como BGR.
            string mio = fondo == null ? "" : string.Format("{0:X2}{1:X2}{2:X2}", fondo.Color.B, fondo.Color.G, fondo.Color.R);
            total++;
            if (mio == p[2] && negrita.ToString() == p[3]) bien++;
            else Console.WriteLine("fila {0} col {1}: Excel «{2}» {3}, nuestro «{4}» {5}", f, col, p[2], p[3], mio, negrita);
        }
        Console.WriteLine("Reglas: {0} de {1} celdas iguales", bien, total);
        return total - bien;
    }

    // BancoExcel.exe graficos <QuickLook> <dll> <libro> <carpeta>: cada gráfico, a su tamaño, en un PNG.
    private static int Graficos(string[] a)
    {
        Assembly dll = Assembly.LoadFrom(a[2]);
        Type libro = dll.GetType("QuickLook.Plugin.OfficeFluido.Libro", true);
        object l = libro.GetMethod("Abrir", BindingFlags.Static | BindingFlags.Public).Invoke(null, new object[] { a[3] });
        Directory.CreateDirectory(a[4]);
        int n = 0;
        foreach (object h in (System.Collections.IList)libro.GetField("Hojas").GetValue(l))
        {
            libro.GetMethod("Pedir").Invoke(l, new[] { h });
            while (!(bool)h.GetType().GetField("Completa").GetValue(h)) System.Threading.Thread.Sleep(5);
            foreach (object d in (System.Collections.IList)h.GetType().GetField("Dibujos").GetValue(h))
            {
                object g = d.GetType().GetField("Grafico").GetValue(d);
                if (!(bool)d.GetType().GetField("EsGrafico").GetValue(d)) continue;
                n++;
                if (g == null) { Console.WriteLine("gráfico {0}: sin dibujar", n); continue; }
                var dibujo = (Drawing)g.GetType().GetMethod("Hecho").Invoke(g, new object[] { 480.0, 293.0 });
                var v = new DrawingVisual();
                using (DrawingContext dc = v.RenderOpen()) { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 480, 293)); dc.DrawDrawing(dibujo); }
                var b = new RenderTargetBitmap(480, 293, 96, 96, PixelFormats.Pbgra32);
                b.Render(v);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(b));
                using (FileStream f = File.Create(Path.Combine(a[4], n.ToString("00") + ".png"))) png.Save(f);
            }
        }
        Console.WriteLine("{0} gráficos", n);
        return 0;
    }

    private static string Norma(string s)
    {
        return s.Replace('\u2007', ' ').Replace('\u00A0', ' ').Replace(" ", "");
    }

    private static int Ver(string[] a)
    {
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        if (a.Contains("-respaldo"))
        {
            a = a.Where(x => x != "-respaldo").ToArray();
            Assembly.LoadFrom(Path.Combine(a[1], @"QuickLook.Plugin\QuickLook.Plugin.OfficeViewer\QuickLook.Plugin.OfficeViewer.dll"));
        }
        Directory.CreateDirectory(a[3]);
        string ajustes = Path.Combine(Path.GetFullPath(a[3]), "ajustes") + "\\";
        Directory.CreateDirectory(ajustes);
        typeof(ContextObject).Assembly.GetType("QuickLook.Common.Helpers.SettingHelper", true).GetField("LocalDataPath", Todo).SetValue(null, ajustes);
        Type tipo = Assembly.LoadFrom(a[2]).GetExportedTypes().First(t => t.IsClass && !t.IsAbstract && typeof(IViewer).IsAssignableFrom(t));
        ((IViewer)Activator.CreateInstance(tipo)).Init();
        Esperar(() => false, 1000);
        int fallos = 0;
        foreach (string f in a.Skip(4))
            try { Probar(tipo, f, a[3]); }
            catch (Exception ex) { fallos++; Console.WriteLine("FALLO " + Path.GetFileName(f) + ": " + ex); }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Esperar(() => false, 500);
        Console.WriteLine("Memoria al acabar: {0} MB", Process.GetCurrentProcess().PrivateMemorySize64 >> 20);
        return fallos;
    }

    private static void Probar(Type tipo, string ruta, string capturas)
    {
        string nombre = Path.GetFileName(ruta);
        var p = (IViewer)Activator.CreateInstance(tipo);
        if (!p.CanHandle(ruta)) throw new Exception("CanHandle = false");
        var c = new ContextObject();
        var r = Stopwatch.StartNew();
        p.Prepare(ruta, c);
        long preparar = r.ElapsedMilliseconds;
        c.IsBusy = true;
        var w = new Window { Left = -5000, Top = 0, Width = 1300, Height = 850, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Background = Brushes.WhiteSmoke };
        w.Show();
        p.View(ruta, c);
        w.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding("ViewerContent") { Source = c });
        if (!Esperar(() => !c.IsBusy, 120000)) throw new Exception("no acaba de cargar");
        // El visor de Syncfusion dice que está listo antes de tener el libro: se espera a que lo tenga.
        PropertyInfo hoja = c.ViewerContent == null ? null : c.ViewerContent.GetType().GetProperty("ActiveGrid");
        if (hoja != null && !Esperar(() => hoja.GetValue(c.ViewerContent, null) != null, 120000)) throw new Exception("no llega el libro");
        w.UpdateLayout();
        // Hasta que la hoja está pintada de verdad.
        w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
        Console.WriteLine("{0}: preparar {1} ms, a la vista {2} ms, memoria {3} MB, contenido {4}", nombre, preparar, r.ElapsedMilliseconds,
            Process.GetCurrentProcess().PrivateMemorySize64 >> 20, c.ViewerContent.GetType().Name);
        Console.WriteLine("  procesador {0:0.0} s, componentes buscados {1}", Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds, resueltos);
        Capturar(w, Path.Combine(capturas, nombre + "_1.png"));

        if (c.ViewerContent.GetType().Name == "VisorLibro")
        {
            object v = c.ViewerContent;
            object libro = v.GetType().GetField("_libro", Todo).GetValue(v);
            Func<UIElement> cuad = () => (UIElement)v.GetType().GetField("_actual", Todo).GetValue(v);
            if (!Esperar(() => (bool)cuad().GetType().GetField("_completa", Todo).GetValue(cuad()), 60000)) throw new Exception("la hoja no acaba");
            Console.WriteLine("  hoja entera: {0} ms, memoria {1} MB", r.ElapsedMilliseconds, Process.GetCurrentProcess().PrivateMemorySize64 >> 20);
            Capturar(w, Path.Combine(capturas, nombre + "_2.png"));

            // Desplazamiento: lo que cuesta cada paso de rueda, con celdas nuevas en cada uno.
            var tiempos = new List<double>();
            for (int i = 0; i < 60; i++)
            {
                var t = Stopwatch.StartNew();
                cuad().RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
                w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Render);
                tiempos.Add(t.Elapsed.TotalMilliseconds);
            }
            tiempos.Sort();
            Console.WriteLine("  rueda: mediana {0:0.0} ms, peor {1:0.0} ms por paso", tiempos[30], tiempos[59]);
            Capturar(w, Path.Combine(capturas, nombre + "_abajo.png"));
            Func<string, object[], object> llamar = (m, q) => cuad().GetType().GetMethod(m, Todo).Invoke(cuad(), q);
            var s = Stopwatch.StartNew();
            llamar("MoverA", new object[] { 0.0, 1e12 });
            w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            Console.WriteLine("  saltar al final: {0} ms", s.ElapsedMilliseconds);
            Capturar(w, Path.Combine(capturas, nombre + "_final.png"));
            llamar("MoverA", new object[] { 0.0, 0.0 });

            llamar("Pulsar", new object[] { new Point(700, 250), false });
            Console.WriteLine("  clic: {0} = {1}", cuad().GetType().GetProperty("Nombre").GetValue(cuad(), null), cuad().GetType().GetProperty("Contenido").GetValue(cuad(), null));
            if (nombre == "surtido.xlsx")
            {
                foreach (int[] q in new[] { new[] { 16, 6 }, new[] { 17, 3 }, new[] { 6, 2 }, new[] { 5, 4 }, new[] { 13, 6 } })
                {
                    llamar("Elegir", new object[] { q[0], q[1], false });
                    Console.WriteLine("  {0} = {1}", cuad().GetType().GetProperty("Nombre").GetValue(cuad(), null), cuad().GetType().GetProperty("Contenido").GetValue(cuad(), null));
                }
                llamar("Elegir", new object[] { 4, 1, false }); llamar("Elegir", new object[] { 6, 5, true });
                Console.WriteLine("  copia:\n" + llamar("Copia", null));
                llamar("Zoom", new object[] { 1.6, new Point(300, 200) });
                w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                Capturar(w, Path.Combine(capturas, nombre + "_zoom.png"));
            }
            var pestanas = (System.Collections.IList)v.GetType().GetField("_pestanas", Todo).GetValue(v);
            for (int i = 0; i < pestanas.Count; i++)
            {
                s.Restart();
                ((RadioButton)pestanas[i]).IsChecked = true;
                w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                Console.WriteLine("  hoja «{0}»: {1} ms", v.GetType().GetProperty("Hoja").GetValue(v, null), s.ElapsedMilliseconds);
                Esperar(() => false, 200);
                Capturar(w, Path.Combine(capturas, nombre + "_hoja" + (i + 1) + ".png"));
            }
        }
        else
        {
            Esperar(() => false, 1500);
            Capturar(w, Path.Combine(capturas, nombre + "_2.png"));
        }
        p.Cleanup();
        w.Close();
        Esperar(() => false, 300);
        using (new FileStream(ruta, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
    }

    private static bool Esperar(Func<bool> listo, int ms)
    {
        var r = Stopwatch.StartNew();
        do
        {
            if (listo()) return true;
            var marco = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => marco.Continue = false));
            Dispatcher.PushFrame(marco);
            System.Threading.Thread.Sleep(1);
        } while (r.ElapsedMilliseconds < ms);
        return listo();
    }

    private static void Capturar(Window w, string ruta)
    {
        w.UpdateLayout();
        var b = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        b.Render(w);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(b));
        using (FileStream f = File.Create(ruta)) png.Save(f);
    }
}
