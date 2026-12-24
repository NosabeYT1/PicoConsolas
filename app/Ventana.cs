// Ventana de la aplicacion. El aspecto esta en Ventana.xaml y la logica sin interfaz en Nucleo.cs.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using IOPath = System.IO.Path;

namespace PicoConsolas
{
    class Fila
    {
        public string Cuando { get; set; }
        public string Tipo { get; set; }
        public string Codigo { get; set; }
        public string Texto { get; set; }
        public bool EsError { get; set; }
        public override string ToString() { return Cuando + "\t" + Tipo + "\t" + Codigo + "\t" + Texto; }
    }

    class Modo
    {
        public string Nombre, Placa, Pasos;
        public string[] Puntos; // hacia GP0, GP1 y GND
        public Color Acento;
    }

    class Ventana
    {
        static readonly Modo[] Modos =
        {
            new Modo { Nombre = "PlayStation 5", Placa = "Placa PS5", Puntos = new[] { "RX", "TX", "GND" }, Acento = Color.FromRgb(0x62, 0xAE, 0xFF),
                Pasos = "Elige el modo antes de unir los cables.\nSuelda RX, TX y GND.\nConecta la corriente y deja la consola en reposo, sin encenderla." },
            new Modo { Nombre = "Xbox Series X", Placa = "AARDVARK", Puntos = new[] { "3  SDA", "1  SCL", "2  GND" }, Acento = Color.FromRgb(0x7C, 0xD1, 0x6E),
                Pasos = "Elige el modo antes de unir los cables.\nSuelda SDA, SCL y GND en el conector AARDVARK.\nConecta la Pico aquí y luego enciende la consola." },
            new Modo { Nombre = "Xbox Series S", Placa = "AARDVARK", Puntos = new[] { "3  SDA", "1  SCL", "2  GND" }, Acento = Color.FromRgb(0x7C, 0xD1, 0x6E),
                Pasos = "Elige el modo antes de unir los cables.\nSuelda SDA, SCL y GND en el conector AARDVARK.\nConecta la Pico aquí y luego enciende la consola." },
            new Modo { Nombre = "Otro equipo (UART)", Placa = "Tu equipo", Puntos = new[] { "RX", "TX", "GND" }, Acento = Color.FromRgb(0x63, 0xD8, 0xCE),
                Pasos = "Mide la señal: debe ser de 3.3 V. Con 5 V dañas la Pico.\nUne TX y GND. RX solo hace falta para enviar.\nElige abajo la velocidad del equipo." },
        };

        public readonly Window Win;
        public readonly ErrorDb Db = new ErrorDb();
        public bool Animar = SystemParameters.ClientAreaAnimation;
        readonly string dataDir = IOPath.Combine(AppDomain.CurrentDomain.BaseDirectory, "datos");
        readonly ObservableCollection<Fila> filas = new ObservableCollection<Fila>();
        readonly RadioButton[] modos;
        readonly ComboBox puertos, baudios;
        readonly Button leer, borrar, forzar, limpiar, guardar, conectar, flashear, actualizar, enviar, verRegistro, avisoSi, avisoNo, probar;
        readonly TextBox registro, comando;
        readonly ListBox lista;
        readonly DispatcherTimer vigia = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        SerialPort port;
        bool lineUp, busy, verLog, buscando;
        int modo;
        string picoCom;     // ultima Pico vista como puerto COM
        bool picoBoot;      // hay una Pico en BOOTSEL
        TaskCompletionSource<string> reply;
        TaskCompletionSource<bool> aviso;
        TaskCompletionSource<string> prueba;
        public Action<string> PicoSimulada = null; // solo para pruebas\Pruebas.cs

        static string T(string es) { return Idioma.T(es); }
        E El<E>(string name) where E : class { return (E)Win.FindName(name); }
        Brush Pincel(string key) { return (Brush)Win.FindResource(key); }

        public Ventana()
        {
            using (var s = new MemoryStream(Recursos.Leer("Ventana.xaml"))) Win = (Window)XamlReader.Load(s);
            modos = Enumerable.Range(0, 4).Select(i => El<RadioButton>("modo" + i)).ToArray();
            puertos = El<ComboBox>("puertos"); baudios = El<ComboBox>("baudios");
            leer = El<Button>("leer"); borrar = El<Button>("borrar"); forzar = El<Button>("forzar");
            limpiar = El<Button>("limpiar"); guardar = El<Button>("guardar"); conectar = El<Button>("conectar");
            flashear = El<Button>("flashear"); probar = El<Button>("probar"); actualizar = El<Button>("actualizar"); enviar = El<Button>("enviar");
            verRegistro = El<Button>("verRegistro"); avisoSi = El<Button>("avisoSi"); avisoNo = El<Button>("avisoNo");
            registro = El<TextBox>("registro"); comando = El<TextBox>("comando"); lista = El<ListBox>("lista");

            lista.ItemsSource = filas;
            filas.CollectionChanged += (s, e) => PintarVacio();
            foreach (var b in new[] { "9600", "38400", "57600", "115200", "230400", "460800", "921600", "1500000" }) baudios.Items.Add(b);
            baudios.SelectedItem = "115200";

            for (int i = 0; i < 4; i++) { int n = i; modos[i].Checked += (s, e) => CambiarModo(n); }
            baudios.SelectionChanged += (s, e) => SendMode();
            leer.Click += LeerClick; borrar.Click += BorrarClick; forzar.Click += ForzarClick;
            limpiar.Click += (s, e) => { if (modo == 3) registro.Clear(); else filas.Clear(); };
            guardar.Click += GuardarClick; flashear.Click += FlashearClick; actualizar.Click += ActualizarClick; enviar.Click += EnviarClick;
            conectar.Click += (s, e) => { if (port == null) Connect(); else Disconnect(T("Desconectado.")); };
            probar.Click += ProbarClick;
            verRegistro.Click += (s, e) => { verLog = !verLog; Acomodar(); };
            comando.TextChanged += (s, e) => Pista();
            comando.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; EnviarClick(s, e); } };
            lista.KeyDown += (s, e) =>
            {
                if (e.Key != Key.C || Keyboard.Modifiers != ModifierKeys.Control || lista.SelectedItem == null) return;
                try { Clipboard.SetText(lista.SelectedItem.ToString()); Estado(T("Código copiado.")); }
                catch (ExternalException) { Estado(T("El portapapeles está ocupado. Intenta de nuevo.")); }
            };
            El<Button>("verPuntos").Click += (s, e) => AbrirPuntos();
            El<Button>("cerrarPuntos").Click += (s, e) => CerrarPuntos();
            El<Button>("origen").Click += (s, e) => Navegar(placa.Pagina);
            El<Button>("guia").Click += (s, e) => Navegar(placa.GuiaPagina);
            visor = new Visor(El<Canvas>("lienzo"), El<Image>("foto"), El<Canvas>("marcas"));
            El<Button>("fotoMas").Click += (s, e) => visor.Zoom(1.4);
            El<Button>("fotoMenos").Click += (s, e) => visor.Zoom(1 / 1.4);
            El<Button>("fotoPuntos").Click += (s, e) => visor.VerPuntos();
            El<Button>("fotoTodo").Click += (s, e) => visor.VerTodo();
            avisoSi.Click += (s, e) => CerrarAviso(true);
            avisoNo.Click += (s, e) => CerrarAviso(false);
            Win.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Escape) return;
                if (El<Grid>("idiomas").IsVisible) { e.Handled = true; if (idiomaElegido) CerrarIdiomas(); }
                else if (aviso != null) { e.Handled = true; CerrarAviso(false); }
                else if (El<Grid>("puntos").IsVisible) { e.Handled = true; CerrarPuntos(); }
            };
            Win.SourceInitialized += (s, e) => BarraOscura();
            Win.Closing += (s, e) => { vigia.Stop(); Disconnect(""); };

            El<Button>("idioma").Click += (s, e) => AbrirIdiomas();
            El<Button>("idiomaEs").Click += (s, e) => ElegirIdioma(false);
            El<Button>("idiomaEn").Click += (s, e) => ElegirIdioma(true);
            Win.Loaded += (s, e) => { if (El<Grid>("idiomas").IsVisible) BotonIdioma().Focus(); };
            GuardarTextos(Win);
            CargarIdioma();
            Traducir();

            LoadCache();
            modos[0].IsChecked = true;
            PintarBases();
            Estado(T("Listo."));
        }

        public void Vigilar()
        {
            vigia.Tick += (s, e) => BuscarPico();
            vigia.Start();
            BuscarPico();
        }

        // ------------------------------------------------------------ idioma
        readonly List<Action> textosFijos = new List<Action>(); // los de Ventana.xaml
        bool idiomaElegido;
        string IdiomaRuta { get { return IOPath.Combine(dataDir, "idioma.txt"); } }
        Button BotonIdioma() { return El<Button>(Idioma.Ingles ? "idiomaEn" : "idiomaEs"); }

        // Recuerda el texto original de cada elemento, para poder ir y volver entre idiomas.
        void GuardarTextos(DependencyObject d)
        {
            var e = d as FrameworkElement;
            if (e != null && e.Name == "idiomas") return; // ya esta en los dos idiomas
            var nombre = System.Windows.Automation.AutomationProperties.GetName(d);
            if (nombre.Length > 0) textosFijos.Add(() => System.Windows.Automation.AutomationProperties.SetName(d, T(nombre)));
            var t = d as TextBlock;
            if (t != null) { var s = t.Text; if (s.Length > 0) textosFijos.Add(() => t.Text = T(s)); return; }
            if (e != null && e.ToolTip is string) { var s = (string)e.ToolTip; textosFijos.Add(() => e.ToolTip = T(s)); }
            var c = d as ContentControl;
            if (c != null && c.Content is string) { var s = (string)c.Content; if (c.Name != "idioma") textosFijos.Add(() => c.Content = T(s)); }
            foreach (var hijo in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>()) GuardarTextos(hijo);
        }

        void CargarIdioma()
        {
            string s = "";
            try { if (File.Exists(IdiomaRuta)) s = File.ReadAllText(IdiomaRuta).Trim(); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            idiomaElegido = s == "es" || s == "en";
            Idioma.Ingles = idiomaElegido ? s == "en" : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "es";
            if (!idiomaElegido) AbrirIdiomas();
        }

        void AbrirIdiomas()
        {
            El<Button>("idiomaEs").Style = (Style)Win.FindResource(Idioma.Ingles ? (object)typeof(Button) : "Principal");
            El<Button>("idiomaEn").Style = (Style)Win.FindResource(Idioma.Ingles ? (object)"Principal" : typeof(Button));
            Ver(El<Grid>("idiomas"), true);
            BotonIdioma().Focus();
        }

        void CerrarIdiomas()
        {
            Ver(El<Grid>("idiomas"), false);
            El<Button>("idioma").Focus();
        }

        void ElegirIdioma(bool ingles)
        {
            Idioma.Ingles = ingles;
            idiomaElegido = true;
            Traducir();
            PintarModo();
            PintarBases();
            Estado(T("Idioma cambiado a español."));
            CerrarIdiomas();
            try
            {
                Directory.CreateDirectory(dataDir);
                File.WriteAllText(IdiomaRuta, ingles ? "en" : "es");
            }
            catch (IOException) { Estado(T("No se pudo guardar el idioma: la app volverá a preguntar.")); }
            catch (UnauthorizedAccessException) { Estado(T("No se pudo guardar el idioma: la app volverá a preguntar.")); }
        }

        void Traducir()
        {
            Win.Title = T("Lector de consolas");
            Win.Language = XmlLanguage.GetLanguage(Idioma.Ingles ? "en" : "es");
            foreach (var a in textosFijos) a();
        }

        // ------------------------------------------------------------ aspecto
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        void BarraOscura()
        {
            var h = new WindowInteropHelper(Win).Handle;
            int on = 1, color = 0x262012; // BGR de "Lateral"
            try
            {
                DwmSetWindowAttribute(h, 20, ref on, 4);
                DwmSetWindowAttribute(h, 35, ref color, 4); // Windows 11; en Windows 10 no hace nada
            }
            catch (DllNotFoundException) { }
        }

        bool IsXbox { get { return modo == 1 || modo == 2; } }

        public void CambiarModo(int n)
        {
            modo = n;
            if (modos[n].IsChecked != true) modos[n].IsChecked = true;
            Win.Resources["Acento"] = new SolidColorBrush(Modos[n].Acento);
            filas.Clear();
            PintarModo();
            SendMode();
        }

        void PintarModo()
        {
            var pasos = El<StackPanel>("pasos");
            pasos.Children.Clear();
            foreach (var t in T(Modos[modo].Pasos).Split('\n'))
            {
                var fila = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                fila.Children.Add(new TextBlock { Text = (pasos.Children.Count + 1) + ".", Width = 20, FontSize = 13.5, LineHeight = 19, Foreground = Pincel("Tenue") });
                fila.Children.Add(new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 19 });
                pasos.Children.Add(fila);
            }
            Dibujar();
            Acomodar();
            Pintar();
            Pista();
        }

        void Acomodar()
        {
            bool solo = modo == 3; // en UART libre el registro es el contenido principal
            bool log = verLog || solo;
            Ver(El<Button>("verPuntos"), !solo);
            Ver(leer, modo == 0); Ver(borrar, modo == 0); Ver(forzar, modo == 0);
            Ver(El<StackPanel>("escucha"), IsXbox); Ver(El<StackPanel>("velocidad"), solo);
            Ver(El<Border>("cajaLista"), !solo); Ver(verRegistro, !solo);
            Ver(El<Border>("cajaRegistro"), log); Ver(El<DockPanel>("cajaComando"), !IsXbox);
            El<RowDefinition>("filaLista").Height = solo ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            El<RowDefinition>("filaRegistro").Height = solo ? new GridLength(1, GridUnitType.Star) : new GridLength(log ? 176 : 0);
            verRegistro.Content = IsXbox ? (log ? T("Ocultar registro") : T("Mostrar registro")) : (log ? T("Ocultar registro y comandos") : T("Mostrar registro y comandos"));
            if (log) registro.ScrollToEnd();
        }

        static void Ver(UIElement e, bool visible) { e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }

        void Pista()
        {
            El<TextBlock>("pista").Text = comando.Text.Length > 0 ? "" : modo == 0 ? "errlog 0" : T("Texto para enviar");
        }

        void Pintar()
        {
            bool on = port != null;
            foreach (var m in modos) m.IsEnabled = !busy;
            baudios.IsEnabled = !busy;
            puertos.IsEnabled = !busy; Ver(puertos, !on && puertos.Items.Count > 0);
            conectar.IsEnabled = !busy && (on || puertos.SelectedItem != null);
            conectar.Content = on ? T("Desconectar") : T("Conectar");
            flashear.IsEnabled = !busy; actualizar.IsEnabled = !busy; El<Button>("idioma").IsEnabled = !busy;
            Ver(probar, on); probar.IsEnabled = !busy;
            // El boton destacado es siempre el siguiente paso.
            bool toca = !on && (picoBoot || picoCom == null);
            flashear.Style = (Style)Win.FindResource(toca ? "Principal" : "Discreto");
            flashear.Content = picoBoot ? T("Flashear Pico") : picoCom != null ? T("Actualizar la Pico") : T("Flashear Pico");
            conectar.Style = (Style)Win.FindResource(!on && !toca ? (object)"Principal" : typeof(Button));
            leer.IsEnabled = borrar.IsEnabled = forzar.IsEnabled = on && !busy;
            comando.IsEnabled = enviar.IsEnabled = on && !busy && !IsXbox;
            El<ProgressBar>("progreso").Visibility = busy ? Visibility.Visible : Visibility.Hidden;
            El<ProgressBar>("progreso").IsIndeterminate = busy;

            string titulo, texto;
            if (on) { titulo = T("Conectada en ") + port.PortName; texto = T("Modo ") + T(Modos[modo].Nombre) + "."; }
            else if (picoBoot) { titulo = T("Lista para flashear"); texto = T("La Pico está en modo BOOTSEL."); }
            else if (picoCom != null) { titulo = T("Pico en ") + picoCom; texto = T("Conéctate, o actualízala si cambiaste de versión."); }
            else { titulo = T("No veo la Pico"); texto = T("Si es nueva: mantén presionado BOOTSEL, conéctala por USB y suelta."); }
            El<TextBlock>("picoTitulo").Text = titulo;
            El<TextBlock>("picoTexto").Text = texto;
            El<Ellipse>("picoPunto").Fill = on ? Pincel("Acento") : picoBoot || picoCom != null ? Pincel("Aviso") : Pincel("Tenue");
            El<Ellipse>("escuchaPunto").Fill = on ? Pincel("Acento") : Pincel("Tenue");
            El<TextBlock>("escuchaTexto").Text = on ? T("Escuchando. Enciende la consola.") : T("Conecta la Pico para escuchar");
            PintarVacio();
        }

        void PintarVacio()
        {
            Ver(El<StackPanel>("vacio"), filas.Count == 0);
            bool on = port != null;
            El<TextBlock>("vacioTitulo").Text = !on ? T("Conecta la Pico para empezar") : IsXbox ? T("Esperando códigos") : T("Todavía no hay lecturas");
            El<TextBlock>("vacioTexto").Text = !on ? T("Cuando esté conectada, aquí verás cada código con su descripción.")
                : IsXbox ? T("Enciende la consola. Los códigos aparecen solos durante el arranque.")
                : T("Pulsa «Leer errores» con la consola en reposo.");
        }

        void PintarBases()
        {
            El<TextBlock>("bases").Text = Db.Ps5Count + Db.XboxCount == 0
                ? T("Sin descripciones de códigos. Descárgalas una vez y quedan guardadas.")
                : T("Descripciones: ") + Db.Ps5Count + T(" de PS5 y ") + Db.XboxCount + T(" de Xbox.");
            actualizar.Content = Db.Ps5Count + Db.XboxCount == 0 ? T("Descargar códigos") : T("Actualizar códigos");
        }

        // Pico y cables: cada cable une el punto de la consola con su pin real.
        void Dibujar()
        {
            var c = El<Canvas>("diagrama");
            var m = Modos[modo];
            c.Children.Clear();
            var oro = new SolidColorBrush(Color.FromRgb(0xE3, 0xBF, 0x6B));
            var plata = new SolidColorBrush(Color.FromRgb(0xC9, 0xD4, 0xD7));
            var verde = new SolidColorBrush(Color.FromRgb(0x1C, 0x7A, 0x57));
            var chip = new SolidColorBrush(Color.FromRgb(0x10, 0x1C, 0x20));
            var hueco = Pincel("Fondo");

            Caja(c, 0, 40, 122, 140, 12, Pincel("Panel2"));
            Texto(c, T(m.Placa), 14, 50, 13, Pincel("Tenue"), false);

            Caja(c, 318, 18, 134, 600, 10, verde);          // placa: sigue por debajo del recorte
            Caja(c, 363, 8, 44, 30, 4, plata);              // USB
            Caja(c, 395, 58, 20, 16, 3, plata);             // BOOTSEL
            Circulo(c, 405, 66, 4, hueco);
            Caja(c, 379, 104, 42, 42, 4, chip);
            Texto(c, "PICO", 384, 166, 12, Brushes.White, true);

            double[] desde = { 92, 124, 156 }, hasta = { 62, 100, 138 };
            string[] pines = { "GP0", "GP1", "GND" };
            var colores = Placa.Cables.Select(x => new SolidColorBrush(x)).ToArray();
            for (int i = 0; i < 14; i++)
            {
                double y = 62 + 38 * i;
                Circulo(c, 441, y, 6, oro); Circulo(c, 441, y, 2.5, hueco);
                if (i >= 3) { Circulo(c, 329, y, 6, oro); Circulo(c, 329, y, 2.5, hueco); }
            }
            for (int i = 0; i < 3; i++)
            {
                var curva = new PathGeometry(new[] { new PathFigure(new Point(108, desde[i]),
                    new PathSegment[] { new BezierSegment(new Point(210, desde[i]), new Point(206, hasta[i]), new Point(329, hasta[i]), true) }, false) });
                var cable = new System.Windows.Shapes.Path { Data = curva, Stroke = colores[i], StrokeThickness = 4,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                c.Children.Add(cable);
                if (Animar)
                {
                    // Un solo trazo tan largo como el cable, que se desliza hasta cubrirlo.
                    cable.StrokeDashArray = new DoubleCollection { 80, 80 };
                    cable.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(62, 0, TimeSpan.FromMilliseconds(420))
                        { BeginTime = TimeSpan.FromMilliseconds(70 * i), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                    cable.StrokeDashOffset = 62;
                }
                Circulo(c, 108, desde[i], 7, colores[i]); Circulo(c, 108, desde[i], 3, hueco);
                Circulo(c, 329, hasta[i], 7, colores[i]); Circulo(c, 329, hasta[i], 3, hueco);
                Texto(c, m.Puntos[i], 14, desde[i] - 11, 15, Pincel("Texto"), true);
                Texto(c, "pin " + (i + 1), 280, hasta[i] - 21, 12, Pincel("Tenue"), false);
                Texto(c, pines[i], 340, hasta[i] - 8, 11.5, Brushes.White, true);
            }
        }

        static void Poner(Canvas c, UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
        static void Caja(Canvas c, double x, double y, double w, double h, double r, Brush b)
        { Poner(c, new Rectangle { Width = w, Height = h, RadiusX = r, RadiusY = r, Fill = b }, x, y); }
        static void Circulo(Canvas c, double x, double y, double r, Brush b)
        { Poner(c, new Ellipse { Width = 2 * r, Height = 2 * r, Fill = b }, x - r, y - r); }
        static void Texto(Canvas c, string t, double x, double y, double size, Brush b, bool fuerte)
        { Poner(c, new TextBlock { Text = t, FontSize = size, Foreground = b, FontWeight = fuerte ? FontWeights.SemiBold : FontWeights.Normal }, x, y); }

        // ------------------------------------------------------------ fotos de los puntos
        Placa placa;
        readonly Visor visor;

        void Navegar(string url)
        {
            try { System.Diagnostics.Process.Start(url); }
            catch (System.ComponentModel.Win32Exception) { Estado(T("No se pudo abrir el navegador: ") + url); }
        }

        public void AbrirPuntos()
        {
            var tabs = El<StackPanel>("pestanas");
            tabs.Children.Clear();
            El<TextBlock>("puntosGuia").Text = modo == 0
                ? T("El modelo (EDM-0xx) está impreso en la placa. Elige el tuyo.")
                : T("La consola se conecta por el conector AARDVARK, de cuatro contactos.");
            foreach (var p in Placa.Todas.Where(x => x.Xbox == IsXbox))
            {
                var cual = p;
                var r = new RadioButton { Content = p.Nombre, GroupName = "placa", Style = (Style)Win.FindResource("Pestana") };
                r.Checked += (s, e) => MostrarPlaca(cual);
                tabs.Children.Add(r);
                if (p.SoloModo == modo || (modo == 0 && tabs.Children.Count == 1)) r.IsChecked = true;
            }
            Ver(El<Grid>("puntos"), true);
            El<Button>("cerrarPuntos").Focus();
        }

        void CerrarPuntos()
        {
            Ver(El<Grid>("puntos"), false);
            El<Button>("verPuntos").Focus();
        }

        async void MostrarPlaca(Placa p)
        {
            placa = p;
            var avisoFoto = El<TextBlock>("fotoAviso");
            visor.Mostrar(null, p);
            Ver(El<StackPanel>("fotoBotones"), false);
            avisoFoto.Text = T("Cargando la foto...");
            Ficha(p);
            try
            {
                var data = p.Incluida ? Recursos.Leer(p.Archivo) : await FotoWeb(p);
                bool revisada = p.Incluida || Uf2.Sha(data) == p.Sha256;
                // Las marcas solo valen sobre la foto exacta que se reviso.
                if (!revisada && p.Marcas != null) throw new InvalidDataException(T("cambió desde que se revisó"));
                var foto = await Task.Run(() => p.Abrir(data));
                if (placa != p) return; // ya eligio otra
                visor.Mostrar(foto, p);
                avisoFoto.Text = "";
                Ver(El<StackPanel>("fotoBotones"), true);
                Ver(El<Button>("fotoPuntos"), p.Foco.HasArea);
                if (!revisada)
                    El<TextBlock>("puntosNota").Text = T("El sitio de origen cambió esta foto desde que la revisé: guíate por sus etiquetas, no por los colores de aquí.");
            }
            catch (Exception ex)
            {
                Log(T("Foto ") + p.Nombre + ": " + ex.Message);
                if (placa != p) return;
                if (p.Respaldo != null) MostrarPlaca(p.Respaldo);
                else avisoFoto.Text = T("No se pudo cargar la foto. Revisa tu conexión, o ábrela en su página con el botón de abajo.");
            }
        }

        void Ficha(Placa p)
        {
            El<TextBlock>("puntosNota").Text = T(p.Nota);
            El<Button>("origen").Content = T("Foto: ") + p.Autor;
            El<Button>("guia").Content = T("Puntos: ") + p.Guia;
            Ver(El<Button>("guia"), p.Guia != null);
            var ley = El<WrapPanel>("leyenda");
            ley.Children.Clear();
            Leyenda(ley, p.Gp0, p.A0, "GP0 (pin 1)");
            Leyenda(ley, p.Gp1, p.A1, "GP1 (pin 2)");
            Leyenda(ley, p.Gnd, p.AGnd, "GND (pin 3)");
        }

        async Task<byte[]> FotoWeb(Placa p)
        {
            var path = IOPath.Combine(dataDir, p.Archivo);
            if (File.Exists(path)) return File.ReadAllBytes(path);
            byte[] data;
            using (var w = new WebClient())
            {
                w.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 PicoConsolas/1.5";
                data = await w.DownloadDataTaskAsync(p.Url);
            }
            if (Uf2.Sha(data) == p.Sha256) // solo se guarda la foto ya revisada
            {
                Directory.CreateDirectory(dataDir);
                File.WriteAllBytes(path, data);
            }
            return data;
        }

        void Leyenda(Panel panel, Color color, string punto, string pin)
        {
            var f = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 28, 0) };
            f.Children.Add(new Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(color), Stroke = Pincel("Texto"), StrokeThickness = 1.5, Margin = new Thickness(0, 1, 9, 0) });
            f.Children.Add(new TextBlock { Text = punto, FontWeight = FontWeights.SemiBold });
            f.Children.Add(new TextBlock { Text = "  →  " + pin + T(" de la Pico") });
            panel.Children.Add(f);
        }

        // ------------------------------------------------------------ avisos
        public Task<bool> Avisar(string titulo, string texto, string si, bool preguntar, bool peligro = false, string no = null)
        {
            if (aviso != null) aviso.TrySetResult(false);
            aviso = new TaskCompletionSource<bool>();
            El<TextBlock>("avisoTitulo").Text = titulo;
            El<TextBlock>("avisoTexto").Text = texto;
            avisoSi.Content = si;
            avisoSi.Style = (Style)Win.FindResource(peligro ? "Peligroso" : "Principal");
            avisoNo.Content = no ?? T("Cancelar");
            Ver(avisoNo, preguntar);
            Ver(El<Grid>("velo"), true);
            (peligro ? avisoNo : avisoSi).Focus();
            return aviso.Task;
        }

        void CerrarAviso(bool r)
        {
            Ver(El<Grid>("velo"), false);
            var a = aviso;
            aviso = null;
            if (a != null) a.TrySetResult(r);
        }

        void Busy(bool b) { busy = b; Pintar(); }
        void Estado(string s) { El<TextBlock>("estado").Text = s; }
        void Log(string s)
        {
            if (registro.Text.Length > 300000) registro.Text = registro.Text.Substring(150000);
            registro.AppendText(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + s + "\r\n");
            registro.ScrollToEnd();
        }
        void Ui(Action a) { Win.Dispatcher.BeginInvoke(a); }
        async Task Fallo(string titulo, Exception ex)
        {
            Log("ERROR " + ex.Message);
            Estado(titulo + ".");
            await Avisar(titulo, ex.Message, T("Entendido"), false);
        }

        // ------------------------------------------------------------ deteccion y flasheo
        async void BuscarPico()
        {
            if (port != null || busy || buscando || puertos.IsDropDownOpen) return;
            buscando = true;
            try
            {
                var r = await Task.Run(() =>
                {
                    var com = new List<string>();
                    try { com = PicoPort.Find(); } catch (ManagementException) { } catch (COMException) { }
                    return Tuple.Create(com, BootDrive.Find() != null, SerialPort.GetPortNames());
                });
                if (port != null || busy) return;
                picoBoot = r.Item2;
                picoCom = r.Item1.FirstOrDefault();
                LlenarPuertos(r.Item1, r.Item3);
                Pintar();
            }
            finally { buscando = false; }
        }

        void LlenarPuertos(List<string> pico, string[] otros)
        {
            var nuevos = pico.Concat(otros).Distinct().ToList();
            if (nuevos.SequenceEqual(puertos.Items.Cast<string>())) return;
            var antes = puertos.SelectedItem as string;
            puertos.Items.Clear();
            foreach (var p in nuevos) puertos.Items.Add(p);
            // Una Pico recien conectada gana sobre cualquier otro puerto elegido.
            if (pico.Count > 0 && !pico.Contains(antes)) puertos.SelectedItem = pico[0];
            else if (antes != null && nuevos.Contains(antes)) puertos.SelectedItem = antes;
            else if (nuevos.Count > 0) puertos.SelectedIndex = 0;
        }

        async void FlashearClick(object sender, RoutedEventArgs e)
        {
            Disconnect("");
            Busy(true);
            try
            {
                var boot = await Task.Run(() => BootDrive.Find());
                var com = await Task.Run(() => PicoPort.Find());
                if (boot == null)
                {
                    if (com.Count == 0)
                    {
                        await Avisar(T("No veo la Pico"), T("1.  Desconéctala del USB.\n2.  Mantén presionado el botón BOOTSEL.\n3.  Conéctala y suelta el botón.\n4.  Pulsa «Flashear Pico» otra vez."), T("Entendido"), false);
                        return;
                    }
                    if (com.Count > 1)
                        throw new InvalidOperationException(T("Hay varias Pico conectadas (") + string.Join(", ", com) + T("). Deja solo una."));
                    if (!await Avisar(T("Actualizar la Pico"), T("Voy a reemplazar el programa (main.py) de la Pico en ") + com[0] + T(". Debe tener MicroPython.\n\nDesconecta antes la consola."), T("Actualizar"), true)) return;
                }
                else
                {
                    if (!await Avisar(T("Flashear la Pico"), boot.Board.Name + T(" en ") + boot.Root + T("\n\nSe instalarán MicroPython y el programa lector. Esto reemplaza lo que tenga la Pico.\n\nDesconecta antes la consola."), T("Flashear"), true)) return;
                    var uf2 = await GetUf2(boot.Board);
                    var before = new HashSet<string>(com);
                    Estado(T("Copiando el firmware a la Pico..."));
                    await Task.Run(() => CopyUf2(uf2, boot.Root));
                    Estado(T("Esperando a que la Pico reinicie..."));
                    com = await Task.Run(() => WaitForPort(before, 30000));
                }
                var files = new Dictionary<string, byte[]>
                {
                    { "modo.txt", Encoding.ASCII.GetBytes(ModeText) },
                    { "main.py", Recursos.Leer("main.py") },
                };
                Estado(T("Subiendo el programa lector..."));
                var name = com[0];
                await Task.Run(() =>
                {
                    using (var link = OpenRetry(name))
                        new RawRepl(link).Upload(files, s => Ui(() => Log(s)));
                });
                await Task.Delay(1200);
                picoBoot = false; picoCom = name;
                LlenarPuertos(new List<string> { name }, SerialPort.GetPortNames());
                puertos.SelectedItem = name;
                Log(T("Pico lista en ") + name + ".");
                Connect();
            }
            catch (Exception ex) { fallo = ex; }
            finally { Busy(false); }
            if (fallo != null) { var ex = fallo; fallo = null; await Fallo(T("No se pudo flashear"), ex); }
        }
        Exception fallo; // C# 5 no permite await dentro de catch

        static SerialLink OpenRetry(string name)
        {
            for (int i = 0; ; i++)
            {
                try { return new SerialLink(name); }
                catch (Exception)
                {
                    if (i == 9) throw; // Windows tarda un poco en liberar el puerto nuevo
                    Thread.Sleep(500);
                }
            }
        }

        async Task<byte[]> GetUf2(Board board)
        {
            var path = IOPath.Combine(dataDir, board.Uf2Name);
            if (File.Exists(path))
            {
                var cached = File.ReadAllBytes(path);
                if (Uf2.Sha(cached) == board.Sha256) return cached;
            }
            Estado(T("Descargando MicroPython de micropython.org..."));
            Log(T("Descargando ") + board.Url);
            byte[] data;
            using (var w = new WebClient()) data = await w.DownloadDataTaskAsync(board.Url);
            if (Uf2.Sha(data) != board.Sha256) throw new InvalidDataException(T("El firmware descargado no coincide con la huella SHA-256 esperada. No se flasheó nada."));
            var bad = Uf2.Check(data, board);
            if (bad != null) throw new InvalidDataException(bad);
            Directory.CreateDirectory(dataDir);
            File.WriteAllBytes(path, data);
            return data;
        }

        static void CopyUf2(byte[] uf2, string root)
        {
            using (var f = new FileStream(IOPath.Combine(root, "firmware.uf2"), FileMode.Create, FileAccess.Write))
            {
                f.Write(uf2, 0, uf2.Length);
                // La Pico reinicia al recibir el ultimo bloque: un error al cerrar es normal.
                try { f.Flush(true); } catch (IOException) { }
            }
        }

        static List<string> WaitForPort(HashSet<string> before, int timeoutMs)
        {
            var limit = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < limit)
            {
                var found = PicoPort.Find().Where(p => !before.Contains(p)).ToList();
                if (found.Count > 0) return found;
                Thread.Sleep(500);
            }
            throw new TimeoutException(T("La Pico no apareció como puerto COM. Desconéctala, conéctala sin presionar BOOTSEL y pulsa «Actualizar la Pico»."));
        }

        // ------------------------------------------------------------ conexion
        string ModeText { get { return modo == 0 ? "ps5" : IsXbox ? "xbox" : "uart " + baudios.SelectedItem; } }

        void SendMode()
        {
            if (port == null) return;
            lineUp = false;
            WriteLine("!mode " + ModeText);
        }

        async void Connect()
        {
            var name = puertos.SelectedItem as string;
            if (name == null) return;
            Exception error = null;
            try
            {
                var p = new SerialPort(name, 115200) { DtrEnable = true, RtsEnable = true, WriteTimeout = 1000, NewLine = "\n", Encoding = Encoding.UTF8 };
                p.Open();
                port = p;
                new Thread(() => ReadLoop(p)) { IsBackground = true }.Start();
                Log(T("Conectado a ") + name);
                Estado(T("Conectado a ") + name + ".");
                WriteLine("!id");
                SendMode();
            }
            catch (Exception ex) { error = ex; }
            Pintar();
            if (error == null) return;
            if (port != null) Disconnect("");
            await Fallo(T("No se pudo abrir ") + name, error);
        }

        void Disconnect(string why)
        {
            var p = port;
            port = null;
            lineUp = false;
            if (reply != null) reply.TrySetResult(null);
            if (prueba != null) prueba.TrySetResult(null);
            if (p == null) return;
            try { p.Dispose(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (why.Length > 0) { Log(why); Estado(why); }
            Pintar();
        }

        void ReadLoop(SerialPort p)
        {
            try
            {
                while (true)
                {
                    var line = p.ReadLine().TrimEnd('\r');
                    Ui(() => { if (port == p) Received(line); });
                }
            }
            catch (Exception)
            {
                Ui(() => { if (port == p) Disconnect(T("Se perdió la conexión con la Pico.")); });
            }
        }

        bool WriteLine(string s)
        {
            if (PicoSimulada != null) { PicoSimulada(s); return true; }
            if (port == null) return false;
            try { port.Write(s + "\n"); return true; }
            catch (Exception ex) { Disconnect(T("Error al escribir: ") + ex.Message); return false; }
        }

        public void Received(string line)
        {
            if (line.Length == 0) return;
            Log(line);
            if (line[0] == '<')
            {
                var text = line.Substring(1);
                // El eco del propio comando no empieza por OK ni NG.
                if (reply != null && Ps5Log.IsFinal(text)) reply.TrySetResult(text);
            }
            else if (line.StartsWith("P,")) AddPost(line);
            else if (line.StartsWith("#prueba ")) { if (prueba != null) prueba.TrySetResult(line.Substring(8)); }
            else if (prueba != null && line == "#error comando desconocido") prueba.TrySetResult("vieja");
            else if (line == "#linea activa") { lineUp = true; Estado(modo == 0 ? T("Señal de la PS5 detectada.") : T("Escuchando a ") + baudios.SelectedItem + T(" baudios.")); }
            else if (line == "#linea esperando") { lineUp = false; Estado(T("Esperando señal de la PS5: revisa los cables y que la fuente esté conectada.")); }
            else if (line == "#linea escuchando") Estado(T("Escuchando códigos de arranque."));
            else if (line.StartsWith("#error")) Estado(T("La Pico avisa: ") + T(line.Substring(6).Trim()));
        }

        void AddPost(string line)
        {
            var p = line.Split(',');
            ulong code;
            if (p.Length < 4 || !ulong.TryParse(p[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) return;
            bool error;
            var text = Db.LookupXbox(modo == 2 ? "XSS" : "XSX", p[1], code, out error);
            Agregar(new Fila { Cuando = DateTime.Now.ToString("HH:mm:ss.fff"), Tipo = p[1], Codigo = "0x" + code.ToString("X4"), Texto = text, EsError = error });
        }

        public void Agregar(Fila f)
        {
            filas.Add(f);
            lista.ScrollIntoView(f);
        }

        // ------------------------------------------------------------ autoprueba
        async void ProbarClick(object sender, RoutedEventArgs e)
        {
            if (!await Avisar(T("Probar la Pico y los cables"), T("1.  Desconecta la consola de la Pico.\n2.  Une entre sí las puntas de los cables de GP0 (pin\u00A01) y GP1 (pin\u00A02). Si no tienes cables, une esos dos pines con un puente.\n3.  Deja suelto el cable de GND.\n\nAntes de enviar nada, la Pico comprueba que no llegue voltaje por esos pines."), T("Empezar"), true)) return;
            while (true)
            {
                Estado(T("Probando la Pico y los cables..."));
                Busy(true);
                string r;
                try { r = await Probar(); }
                finally { Busy(false); }
                string titulo, texto;
                bool bien = Diagnostico(r, out titulo, out texto);
                Log(titulo);
                Estado(titulo + ".");
                if (bien) { await Avisar(titulo, texto, T("Entendido"), false); return; }
                if (!await Avisar(titulo, texto, T("Probar otra vez"), true, false, T("Cerrar"))) return;
            }
        }

        async Task<string> Probar()
        {
            prueba = new TaskCompletionSource<string>();
            var mia = prueba.Task;
            lineUp = false;
            Log("> !test");
            if (WriteLine("!test")) await Task.WhenAny(mia, Task.Delay(3000));
            prueba = null;
            return mia.IsCompleted ? mia.Result : null;
        }

        public static bool Diagnostico(string r, out string titulo, out string texto)
        {
            switch (r)
            {
                case "ok":
                    titulo = T("La Pico y los cables funcionan");
                    texto = T("La Pico envió y recibió bien por GP0 y GP1. Separa los cables antes de conectar la consola.\n\nEsta prueba no revisa el cable de GND ni las soldaduras de la consola.");
                    return true;
                case "abierto":
                    titulo = T("GP0 y GP1 no están unidos");
                    texto = T("Lo que sale por un pin no llega al otro. Revisa que las puntas se toquen y las soldaduras de los pines 1 y 2.\n\nPara saber si es un cable, une los dos pines directamente en la Pico: si así funciona, el fallo está en los cables.");
                    return false;
                case "externo":
                    titulo = T("Llega voltaje a los pines");
                    texto = T("Hay voltaje en GP0 o GP1, así que la Pico no envió nada. Desconecta la consola y revisa que ningún cable toque 3V3, VSYS o VBUS.");
                    return false;
                case "tierra":
                    titulo = T("GP0 o GP1 tocan GND");
                    texto = T("Desconecta la consola y busca un puente de soldadura entre los pines 1, 2 y 3.\n\nSi uniste también el cable de GND, sepáralo y repite la prueba.");
                    return false;
                case "pin":
                    titulo = T("Un pin de la Pico falla");
                    texto = T("La señal pasa en un sentido, pero no en el otro. Repite la prueba uniendo los pines 1 y 2 directamente en la Pico. Si falla igual, GP0 o GP1 puede estar dañado: usa otra Pico.");
                    return false;
                case "datos":
                    titulo = T("Los datos llegan con errores");
                    texto = T("Los cables están unidos, pero parte de los datos se pierde. Usa cables más cortos y revisa que las uniones estén firmes.");
                    return false;
                case "vieja":
                    titulo = T("La Pico tiene un programa anterior");
                    texto = T("Pulsa «Actualizar la Pico» para instalar el que incluye esta prueba.");
                    return false;
                default:
                    titulo = T("La Pico no contestó");
                    texto = T("Desconéctala del USB, conéctala otra vez y repite la prueba. Si sigue igual, pulsa «Actualizar la Pico».");
                    return false;
            }
        }

        // ------------------------------------------------------------ PS5
        async Task<string> Ask(string cmd, int timeoutMs)
        {
            reply = new TaskCompletionSource<string>();
            var mine = reply.Task;
            Log("> " + cmd);
            if (!WriteLine(cmd)) return null;
            await Task.WhenAny(mine, Task.Delay(timeoutMs));
            reply = null;
            return mine.IsCompleted ? mine.Result : null;
        }

        async Task<bool> LineReady()
        {
            if (lineUp) return true;
            await Avisar(T("No hay señal de la PS5"), T("No detecto el TX de la consola en GP1.\n\n•  Conecta la fuente a la corriente.\n•  Revisa que TX y RX no estén invertidos y que GND esté unido.\n\nSi mediste 3.3 V en el TX y aun así no aparece, usa «Forzar TX»."), T("Entendido"), false);
            return false;
        }

        async void LeerClick(object sender, RoutedEventArgs e)
        {
            if (!await LineReady()) return;
            Busy(true);
            try
            {
                filas.Clear();
                int found = 0, answers = 0, rejected = 0;
                for (int i = 0; i <= 10 && port != null; i++)
                {
                    Estado(T("Leyendo registro ") + (i + 1) + T(" de 11..."));
                    var r = await Ask("errlog " + i, 1500);
                    if (r == null) { if (i == 1 && answers == 0) break; continue; }
                    answers++;
                    if (r.StartsWith("NG")) rejected++;
                    var code = Ps5Log.ParseCode(r);
                    if (code == null) continue;
                    found++;
                    Agregar(new Fila { Cuando = "errlog " + i, Tipo = T("Registro"), Codigo = code, Texto = Db.LookupPs5(code) });
                }
                Estado(answers == 0 ? T("La PS5 no respondió. Revisa el cable de RX, o quita la corriente 10 segundos y reintenta.")
                    : found == 1 ? T("Se leyó 1 error.") : found > 1 ? T("Se leyeron ") + found + T(" errores.")
                    : rejected == answers ? T("La PS5 contestó, pero rechazó los comandos (NG). Mira el registro.")
                    : T("La PS5 contestó y no tiene errores guardados."));
            }
            finally { Busy(false); }
        }

        async void BorrarClick(object sender, RoutedEventArgs e)
        {
            if (!await LineReady()) return;
            if (!await Avisar(T("¿Borrar el historial de la PS5?"), T("Los errores guardados en la consola se pierden para siempre. Léelos y guarda el reporte antes."), T("Borrar historial"), true, true)) return;
            Busy(true);
            try
            {
                var r = await Ask("errlog clear", 3000);
                Estado(r == null ? T("La PS5 no respondió.") : r.StartsWith("OK") ? T("Historial borrado.") : T("La PS5 rechazó el borrado: ") + r);
            }
            finally { Busy(false); }
        }

        async void ForzarClick(object sender, RoutedEventArgs e)
        {
            if (await Avisar(T("¿Forzar TX?"), T("La Pico enviará comandos por GP0 (3.3 V) aunque no detecte la consola.\n\nHazlo solo si mediste 3.3 V en las señales y la fuente está conectada."), T("Forzar TX"), true, true)) WriteLine("!force");
        }

        void EnviarClick(object sender, RoutedEventArgs e)
        {
            var c = comando.Text.Trim();
            if (c.Length == 0 || !enviar.IsEnabled) return;
            if (c.StartsWith("!")) { Estado(T("Los comandos con ! son internos de la Pico.")); return; }
            if (modo == 0 && Regex.IsMatch(c, @"^errlog\s+clear", RegexOptions.IgnoreCase)) { Estado(T("Para borrar usa el botón «Borrar historial».")); return; }
            Log("> " + c);
            WriteLine(c);
            comando.Clear();
        }

        // ------------------------------------------------------------ bases y reporte
        void LoadCache()
        {
            try
            {
                var a = IOPath.Combine(dataDir, "ps5.xml");
                var b = IOPath.Combine(dataDir, "xbox.csv");
                if (File.Exists(a)) Db.LoadPs5(File.ReadAllText(a));
                if (File.Exists(b)) Db.LoadXbox(File.ReadAllText(b));
            }
            catch (Exception ex) { Log(T("Descripciones dañadas: ") + ex.Message); }
        }

        async void ActualizarClick(object sender, RoutedEventArgs e)
        {
            Busy(true);
            var problems = new List<string>();
            Estado(T("Descargando descripciones..."));
            foreach (var ps in new[] { true, false })
            {
                try
                {
                    string text;
                    using (var w = new WebClient { Encoding = Encoding.UTF8 })
                    {
                        w.Headers[HttpRequestHeader.UserAgent] = "PicoConsolas/1.5";
                        text = await w.DownloadStringTaskAsync(ps ? ErrorDb.Ps5Url : ErrorDb.XboxUrl);
                    }
                    if (ps) Db.LoadPs5(text); else Db.LoadXbox(text); // valida antes de guardar
                    Directory.CreateDirectory(dataDir);
                    File.WriteAllText(IOPath.Combine(dataDir, ps ? "ps5.xml" : "xbox.csv"), text, Encoding.UTF8);
                }
                catch (Exception ex) { problems.Add((ps ? "PS5: " : "Xbox: ") + ex.Message); }
            }
            PintarBases();
            Estado(problems.Count == 0 ? T("Descripciones actualizadas.") : T("No se pudo completar. ") + string.Join("  ", problems));
            Busy(false);
        }

        async void GuardarClick(object sender, RoutedEventArgs e)
        {
            var d = new Microsoft.Win32.SaveFileDialog { Filter = T("Texto|*.txt"), FileName = T("reporte-") + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt" };
            if (d.ShowDialog(Win) != true) return;
            Exception error = null;
            try
            {
                var t = new StringBuilder(T("Consola: ") + T(Modos[modo].Nombre) + T("\r\nFecha: ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\r\n\r\n");
                foreach (var f in filas) t.AppendLine(f.ToString());
                t.Append(T("\r\n--- Registro ---\r\n")).Append(registro.Text);
                File.WriteAllText(d.FileName, t.ToString(), Encoding.UTF8);
                Estado(T("Reporte guardado."));
            }
            catch (Exception ex) { error = ex; }
            if (error != null) await Fallo(T("No se pudo guardar"), error);
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var app = new Application();
#if PRUEBAS
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            return Pruebas.Run(args);
#else
            var v = new Ventana();
            v.Win.Loaded += (s, e) => v.Vigilar();
            return app.Run(v.Win);
#endif
        }
    }
}
