using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>El libro: la barra con el contenido de la celda, la cuadrícula y las pestañas de las hojas.</summary>
    internal sealed class VisorLibro : UserControl
    {
        private const string Xaml = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Background='#FFF3F3F3' TextElement.Foreground='#FF222222'>
  <Grid.Resources>
    <Style x:Key='pestana' TargetType='RadioButton'>
      <Setter Property='Focusable' Value='False'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='FontSize' Value='12'/>
      <Setter Property='Foreground' Value='#FF444444'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='RadioButton'>
            <Border x:Name='fondo' Background='Transparent' BorderBrush='#FFD0D0D0' BorderThickness='0,0,1,0' Padding='12,0'>
              <Grid>
                <ContentPresenter VerticalAlignment='Center'/>
                <Border x:Name='raya' Height='3' Margin='-12,0' VerticalAlignment='Bottom' Background='{TemplateBinding BorderBrush}'/>
              </Grid>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='fondo' Property='Background' Value='#FFE4E4E4'/></Trigger>
              <Trigger Property='IsChecked' Value='True'>
                <Setter TargetName='fondo' Property='Background' Value='White'/>
                <Setter TargetName='raya' Property='Background' Value='#FF107C41'/>
                <Setter Property='Foreground' Value='#FF107C41'/>
                <Setter Property='FontWeight' Value='SemiBold'/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Grid.Resources>
  <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
  <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
  <DockPanel Grid.ColumnSpan='2' Margin='4'>
    <Border DockPanel.Dock='Left' Width='110' Background='White' BorderBrush='#FFD0D0D0' BorderThickness='1' Margin='0,0,4,0'>
      <TextBlock x:Name='nombre' HorizontalAlignment='Center' VerticalAlignment='Center' TextTrimming='CharacterEllipsis' Margin='4,0'/>
    </Border>
    <TextBox x:Name='contenido' IsReadOnly='True' Background='White' Foreground='#FF222222' BorderBrush='#FFD0D0D0' BorderThickness='1' Padding='4,3'
             MinHeight='26' MaxHeight='84' TextWrapping='Wrap' VerticalScrollBarVisibility='Auto' VerticalContentAlignment='Center'/>
  </DockPanel>
  <Border x:Name='zona' Grid.Row='1' Background='White' BorderBrush='#FFD0D0D0' BorderThickness='0,1,0,1'/>
  <ScrollBar x:Name='vertical' Grid.Row='1' Grid.Column='1' Orientation='Vertical'/>
  <Grid Grid.Row='2' Grid.ColumnSpan='2' Height='28'>
    <Grid.ColumnDefinitions>
      <ColumnDefinition/><ColumnDefinition Width='220'/><ColumnDefinition Width='60'/>
    </Grid.ColumnDefinitions>
    <ScrollViewer x:Name='tira' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Disabled' Focusable='False'>
      <StackPanel x:Name='pestanas' Orientation='Horizontal'/>
    </ScrollViewer>
    <ScrollBar x:Name='horizontal' Grid.Column='1' Orientation='Horizontal' VerticalAlignment='Center' Margin='6,0'/>
    <TextBlock x:Name='escala' Grid.Column='2' HorizontalAlignment='Center' VerticalAlignment='Center' FontSize='12' Cursor='Hand'/>
  </Grid>
</Grid>";

        private readonly Libro _libro;
        private readonly Dictionary<Hoja, Cuadricula> _hechas = new Dictionary<Hoja, Cuadricula>();
        private readonly TextBlock _nombre, _escala;
        private readonly TextBox _contenido;
        private readonly Border _zona;
        private readonly ScrollBar _vertical, _horizontal;
        private readonly List<RadioButton> _pestanas = new List<RadioButton>();
        private Cuadricula _actual;
        private int _n = -1;
        private bool _cerrado;

        /// <summary>El nombre de la hoja que se ve.</summary>
        public string Hoja { get { return _libro.Hojas[_n].Nombre; } }
        public event Action HojaCambiada;

        public VisorLibro(Libro libro)
        {
            _libro = libro;
            UseLayoutRounding = true;
            Focusable = true;
            FocusVisualStyle = null;
            var g = (Grid)XamlReader.Parse(Xaml);
            _nombre = (TextBlock)g.FindName("nombre");
            _escala = (TextBlock)g.FindName("escala");
            _contenido = (TextBox)g.FindName("contenido");
            _zona = (Border)g.FindName("zona");
            _vertical = (ScrollBar)g.FindName("vertical");
            _horizontal = (ScrollBar)g.FindName("horizontal");
            var tira = (ScrollViewer)g.FindName("tira");
            var panel = (StackPanel)g.FindName("pestanas");
            _escala.ToolTip = Textos.EscalaAyuda;
            _escala.MouseLeftButtonDown += (s, e) => _actual.Zoom(1, new Point());
            _vertical.Scroll += (s, e) => _actual.MoverA(_actual.X, _vertical.Value);
            _horizontal.Scroll += (s, e) => _actual.MoverA(_horizontal.Value, _actual.Y);
            tira.PreviewMouseWheel += (s, e) =>
            {
                tira.ScrollToHorizontalOffset(tira.HorizontalOffset - e.Delta);
                e.Handled = true;
            };
            for (int i = 0; i < libro.Hojas.Count; i++)
            {
                int n = i;
                var p = new RadioButton { Style = (Style)g.FindResource("pestana"), Content = new TextBlock { Text = libro.Hojas[i].Nombre }, BorderBrush = Brushes.Transparent };
                p.Checked += (s, e) => Ir(n);
                _pestanas.Add(p);
                panel.Children.Add(p);
            }
            Content = g;
            _pestanas[libro.Activa].IsChecked = true;
            Loaded += (s, e) => _pestanas[_n].BringIntoView();
        }

        public void Cerrar()
        {
            _cerrado = true;
            _libro.Cerrar();
        }

        private void Ir(int n)
        {
            if (n == _n)
                return;
            _n = n;
            Hoja h = _libro.Hojas[n];
            if (_actual != null)
            {
                _actual.VistaCambiada -= PonerBarras;
                _actual.SeleccionCambiada -= PonerCelda;
                _actual.Dormir();
            }
            if (!_hechas.TryGetValue(h, out _actual))
            {
                Cuadricula c = _hechas[h] = _actual = new Cuadricula(_libro, h);
                _actual.Completada += Completada;
                if (h.Completa) Completada();
            }
            _actual.VistaCambiada += PonerBarras;
            _actual.SeleccionCambiada += PonerCelda;
            _zona.Child = _actual;
            PonerBarras();
            PonerCelda();
            _pestanas[n].BringIntoView();
            if (HojaCambiada != null)
                HojaCambiada();
        }

        /// <summary>Una hoja menos por leer: se adelanta la siguiente, para que su pestaña responda al momento.</summary>
        private void Completada()
        {
            if (_cerrado)
                return;
            for (int i = 0; i < _pestanas.Count; i++)
                if (_libro.Hojas[i].Pestana != null)
                    _pestanas[i].BorderBrush = new SolidColorBrush(_libro.Hojas[i].Pestana.Value);
            Hoja h = _libro.Ligero ? _libro.Hojas.FirstOrDefault(x => !x.Pedida) : null;
            if (h == null)
                return;
            _libro.Pedir(h);
            h.Seguir(() =>
            {
                if (h.Completa)
                    Dispatcher.BeginInvoke(new Action(Completada));
            });
        }

        private void PonerBarras()
        {
            PonerBarra(_vertical, _actual.Y, _actual.TotalY, _actual.VistaY);
            PonerBarra(_horizontal, _actual.X, _actual.TotalX, _actual.VistaX);
            _escala.Text = Math.Round(_actual.Escala * 100) + " %";
        }

        private static void PonerBarra(ScrollBar b, double valor, double total, double vista)
        {
            double max = Math.Max(0, total - vista);
            b.IsEnabled = max > 1;
            b.Maximum = max;
            b.ViewportSize = Math.Max(1, vista);
            b.LargeChange = Math.Max(1, vista * 0.9);
            b.SmallChange = 60;
            b.Value = valor;
        }

        private void PonerCelda()
        {
            _nombre.Text = _actual.Nombre;
            string t = _actual.Contenido;
            _contenido.Text = t.Length > 5000 ? t.Substring(0, 5000) + "…" : t;
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseDown(e);
            // La barra del contenido necesita el foco para poder seleccionar texto en ella.
            var d = e.OriginalSource as DependencyObject;
            if (d == null || !_contenido.IsAncestorOf(d))
                Focus();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (_contenido.IsKeyboardFocusWithin)
                return;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && (e.Key == Key.PageDown || e.Key == Key.PageUp))
            {
                int n = _n + (e.Key == Key.PageDown ? 1 : -1);
                if (n >= 0 && n < _pestanas.Count) _pestanas[n].IsChecked = true;
                e.Handled = true;
            }
            else
                e.Handled = _actual.Tecla(e.Key);
        }
    }
}
