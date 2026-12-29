// Banco de pruebas: carga el complemento como lo hace QuickLook, lo mueve y guarda capturas.
// Uso: Banco.exe <QuickLook> <dll del complemento> <carpeta de capturas> <documento>...
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuickLook.Common.Plugin;

internal static class Banco
{
    private const BindingFlags Todo = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static int Main(string[] args)
    {
        string ql = args[0];
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string n = new AssemblyName(e.Name).Name + ".dll";
            string f = Directory.GetFiles(ql, n, SearchOption.AllDirectories).FirstOrDefault();
            return f == null ? null : Assembly.LoadFrom(f);
        };
        return Correr(args);
    }

    private static int Correr(string[] args)
    {
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Assembly.LoadFrom(Path.Combine(args[0], @"QuickLook.Plugin\QuickLook.Plugin.OfficeViewer\QuickLook.Plugin.OfficeViewer.dll"));
        Type tipo = Assembly.LoadFrom(args[1]).GetType("QuickLook.Plugin.OfficeFluido.Plugin", true);
        // Que las pruebas no toquen los ajustes de QuickLook del usuario.
        string ajustes = Path.Combine(Path.GetFullPath(args[2]), "ajustes") + "\\";
        if (Directory.Exists(ajustes)) Directory.Delete(ajustes, true);
        Directory.CreateDirectory(ajustes);
        typeof(ContextObject).Assembly.GetType("QuickLook.Common.Helpers.SettingHelper", true)
            .GetField("LocalDataPath", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, ajustes);
        int fallos = 0;
        ((IViewer)Activator.CreateInstance(tipo)).Init();
        Esperar(() => false, 1500); // QuickLook arranca mucho antes de la primera vista previa
        foreach (string pdf in args.Skip(3))
        {
            try { Probar(tipo, pdf, args[2]); }
            catch (Exception ex) { fallos++; Console.WriteLine("FALLO " + Path.GetFileName(pdf) + ": " + ex); }
        }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Esperar(() => false, 500);
        Console.WriteLine("Memoria al acabar: {0} MB", Process.GetCurrentProcess().PrivateMemorySize64 >> 20);
        return fallos;
    }

    private static void Probar(Type tipo, string pdf, string capturas)
    {
        string nombre = Path.GetFileName(pdf);
        var p = (IViewer)Activator.CreateInstance(tipo);
        if (!p.CanHandle(pdf)) throw new Exception("CanHandle = false");
        var c = new ContextObject();
        var r = Stopwatch.StartNew();
        p.Prepare(pdf, c);
        long preparar = r.ElapsedMilliseconds;
        c.IsBusy = true;
        var w = new Window { Left = -5000, Top = 0, Width = 1300, Height = 900, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Background = Brushes.WhiteSmoke };
        w.Show();
        p.View(pdf, c);
        // Como QuickLook: el contenido puede llegar más tarde.
        w.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding("ViewerContent") { Source = c });
        if (!Esperar(() => !c.IsBusy, 60000)) throw new Exception("no acaba de cargar");
        long primera = r.ElapsedMilliseconds;
        Console.WriteLine("{0}: preparar {1} ms, primera imagen {2} ms, ventana {3:0}x{4:0}, título «{5}», contenido {6}",
            nombre, preparar, primera, c.PreferredSize.Width, c.PreferredSize.Height, c.Title, c.ViewerContent.GetType().Name);

        if (c.ViewerContent.GetType().Name == "Visor")
        {
            object lienzo = c.ViewerContent.GetType().GetField("_lienzo", Todo).GetValue(c.ViewerContent);
            Quieto(lienzo);
            Capturar(w, Path.Combine(capturas, nombre + "_1.png"));
            foreach (double k in new[] { 4.0, 5.0 })
            {
                r.Restart();
                Llamar(lienzo, "Zoom", k, new Point(500, 400));
                Quieto(lienzo);
                Console.WriteLine("  zoom ×{0}: nítido en {1} ms", k, r.ElapsedMilliseconds);
            }
            Capturar(w, Path.Combine(capturas, nombre + "_zoom.png"));
            Llamar(lienzo, "AjustarHoja");
            double s0 = Campo(lienzo, "_s"), y0 = Campo(lienzo, "_oy");
            ((UIElement)lienzo).RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -240) { RoutedEvent = UIElement.MouseWheelEvent });
            Console.WriteLine("  rueda: escala {0:0.00} -> {1:0.00}, posición {2:0} -> {3:0}", s0, Campo(lienzo, "_s"), y0, Campo(lienzo, "_oy"));
            Llamar(lienzo, "AjustarHoja");
            int paginas = (int)c.ViewerContent.GetType().GetField("Paginas").GetValue(c.ViewerContent);
            if (paginas > 1)
            {
                r.Restart();
                Llamar(lienzo, "IrA", paginas - 1);
                Quieto(lienzo);
                Console.WriteLine("  ir a la última: {0} ms, título «{1}»", r.ElapsedMilliseconds, c.Title);
                Esperar(() => false, 700);
                Capturar(w, Path.Combine(capturas, nombre + "_ultima.png"));
                Miniaturas(w, c, lienzo);
                Capturar(w, Path.Combine(capturas, nombre + "_hojas.png"));
            }
        }
        else
        {
            Esperar(() => false, 500);
            Capturar(w, Path.Combine(capturas, nombre + "_otro.png"));
        }
        p.Cleanup();
        w.Close();
        // Con la vista previa cerrada el fichero tiene que quedar libre.
        Esperar(() => false, 300);
        using (new FileStream(pdf, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
    }

    /// <summary>Clic en miniaturas y en el botón de la rueda, sobre lo que hay de verdad bajo ese punto.</summary>
    private static void Miniaturas(Window w, ContextObject c, object lienzo)
    {
        var lista = (ListBox)c.ViewerContent.GetType().GetField("_lista", Todo).GetValue(c.ViewerContent);
        Llamar(lienzo, "IrA", 0);
        Esperar(() => false, 300);
        foreach (double k in new[] { 1.0, 0.3 })
        {
            Llamar(lienzo, "ZoomCentrado", k);
            foreach (int n in new[] { 2, 1, 1, 0 })
            {
                if (n >= lista.Items.Count) continue;
                Pulsar(w, (FrameworkElement)lista.ItemContainerGenerator.ContainerFromIndex(n));
                int actual = (int)lienzo.GetType().GetField("_actual", Todo).GetValue(lienzo);
                Console.WriteLine("  clic en la miniatura {0} -> hoja {1}, marcada {2}", n + 1, actual + 1, lista.SelectedIndex + 1);
                if (actual != n || lista.SelectedIndex != n) throw new Exception("el clic en la miniatura no va a su hoja");
            }
        }
        var panel = lista.Parent as DockPanel;
        if (panel == null) return;
        foreach (string boton in new[] { "hojas", "zoom", "hojas" })
        {
            Llamar(lienzo, "AjustarHoja");
            Pulsar(w, (FrameworkElement)((FrameworkElement)panel.Children[0]).FindName(boton));
            double s0 = Campo(lienzo, "_s"), y0 = Campo(lienzo, "_oy");
            ((UIElement)lienzo).RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
            bool zoom = Campo(lienzo, "_s") != s0;
            Console.WriteLine("  botón «{0}»: la rueda {1} ({2:0} -> {3:0})", boton, zoom ? "amplía" : "recorre", y0, Campo(lienzo, "_oy"));
            if (zoom != (boton == "zoom")) throw new Exception("la rueda no hace lo elegido");
        }
        var otro = Activator.CreateInstance(c.ViewerContent.GetType(), lienzo.GetType().GetField("_doc", Todo).GetValue(lienzo));
        object l2 = otro.GetType().GetField("_lienzo", Todo).GetValue(otro);
        bool guardado = !(bool)l2.GetType().GetField("RuedaAmplia").GetValue(l2);
        otro.GetType().GetMethod("Cerrar").Invoke(otro, null);
        Console.WriteLine("  al volver a abrir recuerda «hojas»: {0}", guardado);
        if (!guardado) throw new Exception("no recuerda la elección");
        Pulsar(w, (FrameworkElement)((FrameworkElement)panel.Children[0]).FindName("zoom"));
    }

    private static void Pulsar(Window w, FrameworkElement e)
    {
        Point p = e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), w);
        var bajo = w.InputHitTest(p) as UIElement;
        if (bajo == null) throw new Exception("no hay nada bajo el ratón");
        var raton = System.Windows.Input.Mouse.PrimaryDevice;
        bool hecho = false;
        foreach (RoutedEvent ev in new[] { UIElement.PreviewMouseDownEvent, UIElement.MouseDownEvent, UIElement.PreviewMouseUpEvent, UIElement.MouseUpEvent })
        {
            var a = new System.Windows.Input.MouseButtonEventArgs(raton, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = ev };
            // Como hace WPF: si la fase previa queda atendida, la otra ya nace atendida.
            a.Handled = hecho;
            bajo.RaiseEvent(a);
            hecho = ev == UIElement.PreviewMouseDownEvent && a.Handled;
        }
        // Con el ratón simulado IsMouseOver es falso y ButtonBase no genera el clic: se completa a mano.
        var radio = e as RadioButton;
        if (radio != null) { radio.ReleaseMouseCapture(); radio.IsChecked = true; }
        Esperar(() => false, 50);
    }

    private static void Llamar(object o, string metodo, params object[] a)
    {
        o.GetType().GetMethod(metodo, Todo).Invoke(o, a);
    }

    private static double Campo(object o, string campo)
    {
        return (double)o.GetType().GetField(campo, Todo).GetValue(o);
    }

    private static void Quieto(object lienzo)
    {
        FieldInfo f = lienzo.GetType().GetField("_ocupado", Todo);
        if (!Esperar(() => !(bool)f.GetValue(lienzo), 60000)) throw new Exception("el lienzo no acaba nunca");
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
