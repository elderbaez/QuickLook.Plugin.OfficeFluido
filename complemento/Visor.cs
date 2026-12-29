using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Common.Helpers;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>El lienzo con sus barras y, si hay varias hojas, la columna de miniaturas.</summary>
    internal sealed class Visor : UserControl
    {
        public const double AnchoMiniaturas = 150;

        private const string XamlLista = @"
<ListBox xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
         xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
         Background='Transparent' BorderThickness='0' Focusable='False' HorizontalContentAlignment='Center'
         ScrollViewer.HorizontalScrollBarVisibility='Disabled'
         VirtualizingStackPanel.IsVirtualizing='True' VirtualizingStackPanel.VirtualizationMode='Recycling'>
  <ListBox.ItemContainerStyle>
    <Style TargetType='ListBoxItem'>
      <Setter Property='Focusable' Value='False'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='ListBoxItem'>
            <Border Background='Transparent' Padding='8,6'><ContentPresenter HorizontalAlignment='Center'/></Border>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </ListBox.ItemContainerStyle>
  <ListBox.ItemTemplate>
    <DataTemplate>
      <StackPanel>
        <Border x:Name='marco' Width='{Binding Ancho}' Height='{Binding Alto}' Background='White'
                BorderBrush='#80808080' BorderThickness='1' SnapsToDevicePixels='True'>
          <Image Source='{Binding Imagen}' Stretch='Fill' RenderOptions.BitmapScalingMode='HighQuality'/>
        </Border>
        <TextBlock Text='{Binding Numero}' HorizontalAlignment='Center' Margin='0,3,0,0' FontSize='11'
                   Foreground='{DynamicResource WindowTextForeground}'/>
      </StackPanel>
      <DataTemplate.Triggers>
        <DataTrigger Binding='{Binding IsSelected, RelativeSource={RelativeSource AncestorType=ListBoxItem}}' Value='True'>
          <Setter TargetName='marco' Property='BorderBrush' Value='#FF2F7DE1'/>
          <Setter TargetName='marco' Property='BorderThickness' Value='2'/>
        </DataTrigger>
      </DataTemplate.Triggers>
    </DataTemplate>
  </ListBox.ItemTemplate>
</ListBox>";

        // Dos mitades de un mismo botón; la elegida, en azul.
        private const string XamlRueda = @"
<StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
            xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Margin='10,8,10,6'>
  <StackPanel.Resources>
    <Style x:Key='mitad' TargetType='RadioButton'>
      <Setter Property='Focusable' Value='False'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='FontSize' Value='12'/>
      <Setter Property='Foreground' Value='{DynamicResource WindowTextForeground}'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='RadioButton'>
            <Border x:Name='fondo' Background='#20808080' BorderBrush='#80808080' BorderThickness='1' Padding='4,4'>
              <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'>
                <Setter TargetName='fondo' Property='Background' Value='#50808080'/>
              </Trigger>
              <Trigger Property='IsChecked' Value='True'>
                <Setter TargetName='fondo' Property='Background' Value='#FF1F6FD6'/>
                <Setter TargetName='fondo' Property='BorderBrush' Value='#FF1F6FD6'/>
                <Setter Property='Foreground' Value='White'/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </StackPanel.Resources>
  <TextBlock x:Name='titulo' FontSize='11' Margin='0,0,0,4' HorizontalAlignment='Center' Foreground='{DynamicResource WindowTextForeground}'/>
  <UniformGrid Columns='2'>
    <RadioButton x:Name='zoom' Style='{StaticResource mitad}'/>
    <RadioButton x:Name='hojas' Style='{StaticResource mitad}'/>
  </UniformGrid>
</StackPanel>";

        private const string Dominio = "QuickLook.Plugin.OfficeFluido";
        private const string AjusteRueda = "RuedaAmplia";

        private readonly Lienzo _lienzo;
        private readonly ScrollBar _vertical, _horizontal;
        private readonly ListBox _lista;
        private readonly Miniaturas _miniaturas;
        private bool _siguiendo;

        public event Action HojaCambiada;
        public event Action Lista;

        public readonly int Paginas;

        public Visor(Documento doc)
        {
            Paginas = doc.Paginas;
            UseLayoutRounding = true;
            Focusable = true;
            FocusVisualStyle = null;

            _lienzo = new Lienzo(doc);
            _vertical = new ScrollBar { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Right };
            _horizontal = new ScrollBar { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            _vertical.Scroll += (s, e) => _lienzo.MoverA(_lienzo.X, _vertical.Value);
            _horizontal.Scroll += (s, e) => _lienzo.MoverA(_horizontal.Value, _lienzo.Y);

            // Las barras van encima del lienzo: si le quitaran sitio, ajustar la hoja no acabaría nunca.
            var zona = new Grid { Background = new SolidColorBrush(Color.FromArgb(0x18, 0x80, 0x80, 0x80)) };
            zona.Children.Add(_lienzo);
            zona.Children.Add(_vertical);
            zona.Children.Add(_horizontal);

            var todo = new Grid();
            todo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            todo.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(zona, 1);
            todo.Children.Add(zona);

            if (Paginas > 1)
            {
                _miniaturas = new Miniaturas(doc, Dispatcher);
                _lista = (ListBox)XamlReader.Parse(XamlLista);
                _lista.ItemsSource = _miniaturas.Hojas;
                _lista.SelectedIndex = 0;
                _lista.SelectionChanged += (s, e) =>
                {
                    if (!_siguiendo && _lista.SelectedIndex >= 0)
                        _lienzo.IrA(_lista.SelectedIndex);
                };
                // ListBoxItem solo se selecciona con el ratón si admite el foco, y aquí no lo admite (las
                // teclas son del visor). Así, además, pulsar la hoja ya elegida vuelve a ella.
                _lista.PreviewMouseLeftButtonDown += (s, e) =>
                {
                    var origen = e.OriginalSource as DependencyObject;
                    var item = origen == null ? null : ItemsControl.ContainerFromElement(_lista, origen);
                    int n = item == null ? -1 : _lista.ItemContainerGenerator.IndexFromContainer(item);
                    if (n < 0)
                        return; // la barra de desplazamiento o el hueco
                    e.Handled = true;
                    _lienzo.IrA(n);
                };

                FrameworkElement rueda = BotonRueda();
                DockPanel.SetDock(rueda, Dock.Top);
                var columna = new DockPanel { Width = AnchoMiniaturas };
                columna.Children.Add(rueda);
                columna.Children.Add(_lista);
                todo.Children.Add(columna);
            }
            Content = todo;

            _lienzo.VistaCambiada += PonerBarras;
            _lienzo.HojaCambiada += SeguirHoja;
            _lienzo.Lista += () =>
            {
                if (_miniaturas != null)
                    _miniaturas.Empezar();
                if (Lista != null)
                    Lista();
            };
            PonerBarras();
        }

        /// <summary>El botón que elige qué hace la rueda. La elección se guarda con los ajustes de QuickLook.</summary>
        private FrameworkElement BotonRueda()
        {
            var panel = (FrameworkElement)XamlReader.Parse(XamlRueda);
            var zoom = (RadioButton)panel.FindName("zoom");
            var hojas = (RadioButton)panel.FindName("hojas");
            ((TextBlock)panel.FindName("titulo")).Text = Textos.Rueda;
            zoom.Content = Textos.RuedaZoom;
            zoom.ToolTip = Textos.RuedaZoomAyuda;
            hojas.Content = Textos.RuedaHojas;
            hojas.ToolTip = Textos.RuedaHojasAyuda;

            _lienzo.RuedaAmplia = SettingHelper.Get(AjusteRueda, true, Dominio);
            (_lienzo.RuedaAmplia ? zoom : hojas).IsChecked = true;
            zoom.Checked += (s, e) => ElegirRueda(true);
            hojas.Checked += (s, e) => ElegirRueda(false);
            return panel;
        }

        private void ElegirRueda(bool amplia)
        {
            _lienzo.RuedaAmplia = amplia;
            SettingHelper.Set(AjusteRueda, amplia, Dominio);
        }

        public int Actual { get { return _lienzo.Actual; } }

        public void Cerrar()
        {
            _lienzo.Cerrar();
            if (_miniaturas != null)
                _miniaturas.Cerrar();
        }

        private void SeguirHoja()
        {
            if (_lista != null)
            {
                _siguiendo = true;
                _lista.SelectedIndex = _lienzo.Actual;
                _lista.ScrollIntoView(_lista.SelectedItem);
                _siguiendo = false;
            }
            if (HojaCambiada != null)
                HojaCambiada();
        }

        private void PonerBarras()
        {
            PonerBarra(_vertical, _lienzo.Y, _lienzo.AltoTotal, _lienzo.ActualHeight);
            PonerBarra(_horizontal, _lienzo.X, _lienzo.AnchoTotal, _lienzo.ActualWidth);
        }

        private static void PonerBarra(ScrollBar b, double valor, double total, double vista)
        {
            double max = total - vista;
            b.Visibility = vista > 0 && max > 1 ? Visibility.Visible : Visibility.Collapsed;
            b.Minimum = 0;
            b.Maximum = Math.Max(0, max);
            b.ViewportSize = Math.Max(1, vista);
            b.LargeChange = Math.Max(1, vista * 0.9);
            b.SmallChange = 60;
            b.Value = valor;
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseDown(e);
            Focus();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            e.Handled = true;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && (e.Key == Key.C || e.Key == Key.Insert || e.Key == Key.A))
            {
                if (e.Key == Key.A)
                    _lienzo.SeleccionarTodo();
                else
                    _lienzo.Copiar();
                return;
            }
            switch (e.Key)
            {
                case Key.PageDown: _lienzo.IrA(_lienzo.Actual + 1); break;
                case Key.PageUp: _lienzo.IrA(_lienzo.Actual - 1); break;
                case Key.Home: _lienzo.IrA(0); break;
                case Key.End: _lienzo.IrA(Paginas - 1); break;
                case Key.Add:
                case Key.OemPlus: _lienzo.ZoomCentrado(1.25); break;
                case Key.Subtract:
                case Key.OemMinus: _lienzo.ZoomCentrado(0.8); break;
                case Key.D0:
                case Key.NumPad0: _lienzo.AjustarHoja(); break;
                default: e.Handled = false; break;
            }
        }
    }

    /// <summary>Una hoja en la columna de miniaturas. Se pide al hacerse visible (al leer Imagen).</summary>
    internal sealed class Miniatura : INotifyPropertyChanged
    {
        private readonly Miniaturas _todas;
        private double _ancho = 85, _alto = 120;

        public event PropertyChangedEventHandler PropertyChanged;

        public readonly int N;
        public BitmapSource Hecha;
        public bool Pedida;

        public Miniatura(Miniaturas todas, int n)
        {
            _todas = todas;
            N = n;
        }

        public string Numero { get { return (N + 1).ToString(); } }
        public double Ancho { get { return _ancho; } }
        public double Alto { get { return _alto; } }

        public ImageSource Imagen
        {
            get
            {
                if (Hecha == null)
                    _todas.Pedir(this);
                return Hecha;
            }
        }

        public void Poner(BitmapSource b, double ancho, double alto)
        {
            Hecha = b;
            _ancho = ancho;
            _alto = alto;
            if (PropertyChanged != null)
                PropertyChanged(this, new PropertyChangedEventArgs("")); // todas las propiedades
        }
    }

    /// <summary>Pinta las miniaturas en un hilo aparte de baja prioridad, primero la última pedida.</summary>
    internal sealed class Miniaturas
    {
        private const double Lado = 120;
        /// <summary>Lo que cabe en la columna con la barra de desplazamiento.</summary>
        private const double MaxAncho = 108;
        private const int Maximo = 300;

        private readonly Documento _doc;
        private readonly System.Windows.Threading.Dispatcher _dispatcher;
        private readonly Stack<Miniatura> _pedidas = new Stack<Miniatura>();
        private readonly Queue<Miniatura> _hechas = new Queue<Miniatura>();
        private bool _empezado, _cerrado;

        public readonly Miniatura[] Hojas;

        public Miniaturas(Documento doc, System.Windows.Threading.Dispatcher dispatcher)
        {
            _doc = doc;
            _dispatcher = dispatcher;
            Hojas = Enumerable.Range(0, doc.Paginas).Select(n => new Miniatura(this, n)).ToArray();
        }

        /// <summary>Se llama cuando ya se ve la primera hoja, para no robarle tiempo.</summary>
        public void Empezar()
        {
            if (_empezado || _cerrado)
                return;
            _empezado = true;
            _doc.Tomar();
            Documento.Hilo("miniaturas", ThreadPriority.BelowNormal, Pintor);
        }

        public void Cerrar()
        {
            lock (_pedidas)
            {
                _cerrado = true;
                Monitor.Pulse(_pedidas);
            }
        }

        public void Pedir(Miniatura m)
        {
            if (m.Pedida)
                return;
            m.Pedida = true;
            lock (_pedidas)
            {
                _pedidas.Push(m);
                Monitor.Pulse(_pedidas);
            }
        }

        private void Pintor()
        {
            try
            {
                while (true)
                {
                    Miniatura m;
                    lock (_pedidas)
                    {
                        while (_pedidas.Count == 0 && !_cerrado)
                            Monitor.Wait(_pedidas);
                        if (_cerrado)
                            return;
                        m = _pedidas.Pop();
                    }
                    Size t = _doc.Tam(m.N);
                    double k = Math.Min(Lado / t.Height, MaxAncho / t.Width);
                    // Al doble, para que se vea bien también en pantallas con escala.
                    int w = Math.Max(1, (int)Math.Round(t.Width * k * 2)), h = Math.Max(1, (int)Math.Round(t.Height * k * 2));
                    BitmapSource b = _doc.Pintar(m.N, k * 2, 0, 0, w, h, 192, true);
                    if (b != null)
                        _dispatcher.BeginInvoke(new Action(() => Hecha(m, b, Math.Max(8, w / 2.0), Math.Max(8, h / 2.0))));
                }
            }
            finally
            {
                _doc.Soltar();
            }
        }

        private void Hecha(Miniatura m, BitmapSource b, double ancho, double alto)
        {
            m.Poner(b, ancho, alto);
            _hechas.Enqueue(m);
            if (_hechas.Count > Maximo)
            {
                // Las más antiguas se olvidan; si vuelven a verse, se piden otra vez.
                Miniatura vieja = _hechas.Dequeue();
                vieja.Hecha = null;
                vieja.Pedida = false;
            }
        }
    }
}
