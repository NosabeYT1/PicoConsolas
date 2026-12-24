using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PicoConsolas
{
    // Imita el REPL crudo de MicroPython lo justo para probar la subida.
    class FakePico : ILink
    {
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
        public bool Rebooted, Corrupt;
        public string Version = "(1, 29, 0, '')";
        readonly Queue<byte> output = new Queue<byte>();
        readonly StringBuilder code = new StringBuilder();
        readonly List<byte> tmp = new List<byte>();
        bool raw;
        void Out(string s) { foreach (var b in Encoding.ASCII.GetBytes(s)) output.Enqueue(b); }
        public int Read(byte[] b, int ms) { int n = 0; while (n < b.Length && n < 7 && output.Count > 0) b[n++] = output.Dequeue(); return n; }
        public void Write(byte[] d)
        {
            foreach (var b in d)
            {
                if (b == 1) { raw = true; code.Clear(); Out("raw REPL; CTRL-B to exit\r\n>"); }
                else if (b == 2) raw = false;
                else if (b == 3) code.Clear();
                else if (b == 4) { if (raw) Run(); else Rebooted = true; }
                else code.Append((char)b);
            }
        }
        void Run()
        {
            var c = code.ToString(); code.Clear();
            string stdout = "";
            var hex = Regex.Match(c, "unhexlify\\('([0-9A-F]+)'\\)");
            if (c.Contains("sys.implementation")) stdout = Version + "\r\n";
            else if (c.Contains("open('tmp.new','wb')")) tmp.Clear();
            else if (hex.Success)
            {
                var h = hex.Groups[1].Value;
                for (int i = 0; i < h.Length; i += 2) tmp.Add(Convert.ToByte(h.Substring(i, 2), 16));
                stdout = "256\r\n";
            }
            else if (c.Contains("sha256")) stdout = Uf2.Sha(Corrupt ? new byte[1] : tmp.ToArray()) + "\r\n";
            var ren = Regex.Match(c, "rename\\('tmp.new','(.+?)'\\)");
            if (ren.Success) Files[ren.Groups[1].Value] = tmp.ToArray();
            Out("OK" + stdout + "\x04\x04>");
        }
    }

    static class Pruebas
    {
        static void Check(bool ok, string what) { if (!ok) throw new Exception("FALLA: " + what); Console.WriteLine("ok  " + what); }
        static bool Throws(Action a) { try { a(); return false; } catch (Exception) { return true; } }

        static byte[] Png(Visual v, int w, int h)
        {
            var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v);
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
            using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); }
        }

        static void Icono(string path)
        {
            var sizes = new[] { 16, 32, 48, 256 };
            var png = sizes.Select(n =>
            {
                var v = new DrawingVisual();
                using (var d = v.RenderOpen())
                {
                    double k = n / 32.0;
                    d.PushTransform(new ScaleTransform(k, k));
                    d.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x7A, 0x57)), null, new Rect(0, 0, 32, 32), 7, 7);
                    var onda = new Pen(Brushes.White, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                    d.DrawGeometry(null, onda, Geometry.Parse("M5,21 L10,21 L10,11 L16,11 L16,21 L22,21 L22,11 L27,11"));
                }
                return Png(v, n, n);
            }).ToArray();
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int pos = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); w.Write((short)0); w.Write((short)1); w.Write((short)32); // 256 se guarda como 0
                    w.Write(png[i].Length); w.Write(pos); pos += png[i].Length;
                }
                foreach (var p in png) w.Write(p);
            }
        }

        static void Foto(Ventana v, string path)
        {
            v.Win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            var c = (FrameworkElement)v.Win.Content;
            var fondo = new DrawingVisual();
            using (var d = fondo.RenderOpen())
            {
                var r = new Rect(0, 0, c.ActualWidth, c.ActualHeight);
                d.DrawRectangle(v.Win.Background, null, r); d.DrawRectangle(new VisualBrush(c) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = r }, null, r);
            }
            File.WriteAllBytes(path, Png(fondo, (int)c.ActualWidth, (int)c.ActualHeight));
        }

        static void Boton(Ventana v, string nombre)
        {
            ((System.Windows.Controls.Button)v.Win.FindName(nombre)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }

        // Espera la foto y comprueba que sea la buena y no la de respaldo.
        static void Esperar(Ventana v, string nombre)
        {
            var img = (System.Windows.Controls.Image)v.Win.FindName("foto");
            var fin = DateTime.UtcNow.AddSeconds(25);
            while (img.Source == null && DateTime.UtcNow < fin) Turno(v);
            Check(img.Source != null, "foto " + nombre);
            var p = Placa.Todas.First(x => x.Nombre == nombre);
            var b = (System.Windows.Media.Imaging.BitmapSource)img.Source;
            if (p.Recorte.HasArea) Check(b.PixelWidth == p.Recorte.Width && b.PixelHeight == p.Recorte.Height, "foto grande " + nombre + " " + b.PixelWidth + "x" + b.PixelHeight);
        }

        static void Marcas()
        {
            foreach (var p in Placa.Todas.Where(x => x.Marcas != null))
            {
                Check(p.Marcas.Length == 3 && p.Respaldo != null, "marcas " + p.Nombre);
                var foco = p.FocoEnVista(p.Recorte.Width, p.Recorte.Height);
                Check(new Rect(0, 0, p.Recorte.Width, p.Recorte.Height).Contains(foco) && p.Marcas.All(m => foco.Contains(p.EnVista(m.En))), "puntos a la vista " + p.Nombre);
            }
            // Conector AARDVARK visto con el texto al derecho: 1 arriba a la izquierda, 2 a su derecha, 3 debajo del 1.
            foreach (var p in Placa.Todas.Where(x => x.Xbox))
            {
                Point sda = p.EnVista(p.Marcas[0].En), scl = p.EnVista(p.Marcas[1].En), gnd = p.EnVista(p.Marcas[2].En);
                Check(sda.X == scl.X && sda.Y > scl.Y && gnd.Y == scl.Y && gnd.X > scl.X, "orden de pines " + p.Nombre);
            }
        }

        // Sin la foto buena debe salir el esquema incluido, con sus propios colores y sin marcas de la app.
        static void SinConexion(Ventana v)
        {
            var p = Placa.Todas.First(x => x.Nombre == "Series X");
            string url = p.Url, archivo = p.Archivo;
            p.Url = "http://127.0.0.1:9/"; p.Archivo = "no_existe.jpg";
            v.AbrirPuntos();
            var img = (System.Windows.Controls.Image)v.Win.FindName("foto");
            var fin = DateTime.UtcNow.AddSeconds(25);
            while (img.Source == null && DateTime.UtcNow < fin) Turno(v);
            Check(img.Source != null && ((System.Windows.Media.Imaging.BitmapSource)img.Source).PixelWidth == p.Respaldo.Recorte.Width
                && ((System.Windows.Controls.Canvas)v.Win.FindName("marcas")).Children.Count == 0, "esquema de respaldo sin conexion");
            p.Url = url; p.Archivo = archivo;
        }

        static void Turno(Ventana v)
        {
            var marco = new DispatcherFrame();
            v.Win.Dispatcher.BeginInvoke(new Action(() => marco.Continue = false), DispatcherPriority.ApplicationIdle);
            Dispatcher.PushFrame(marco);
            System.Threading.Thread.Sleep(20);
        }

        static bool Visible(Ventana v, string nombre) { return ((UIElement)v.Win.FindName(nombre)).Visibility == Visibility.Visible; }

        static IEnumerable<string> Textos(DependencyObject d)
        {
            var e = d as FrameworkElement;
            if (e != null && (e.Name == "idiomas" || e.Name == "registro")) yield break;
            var t = d as System.Windows.Controls.TextBlock;
            var c = d as System.Windows.Controls.ContentControl;
            if (t != null) yield return t.Text;
            if (c != null && c.Content is string) yield return (string)c.Content;
            if (e != null && e.ToolTip is string) yield return (string)e.ToolTip;
            yield return System.Windows.Automation.AutomationProperties.GetName(d);
            foreach (var h in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>()) foreach (var x in Textos(h)) yield return x;
        }

        static void SinEspanol(Ventana v, string donde)
        {
            var malos = Textos(v.Win).Where(x => Regex.IsMatch(x, @"[áéíóúñ¿«]|\b(la|el|los|de|con|para|una?|no hay|registro|foto)\b", RegexOptions.IgnoreCase) && x != "Idioma / Language").ToList();
            Check(malos.Count == 0, "todo en ingles: " + donde + (malos.Count > 0 ? " -> " + string.Join(" | ", malos) : ""));
        }

        // Cada texto que el codigo pide traducir debe estar en Idioma.cs.
        static void Traducciones()
        {
            foreach (var f in new[] { "Ventana.cs", "Nucleo.cs" })
                foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine("app", f)), "\\bT\\(\"((?:[^\"\\\\]|\\\\.)*)\"\\)"))
                {
                    var t = Regex.Unescape(m.Groups[1].Value);
                    if (!Idioma.Tiene(t)) throw new Exception("FALLA: sin traducir en " + f + ": " + t);
                }
            foreach (var p in Placa.Todas.Concat(Placa.Todas.Where(x => x.Respaldo != null).Select(x => x.Respaldo)))
                if (!Idioma.Tiene(p.Nota)) throw new Exception("FALLA: nota sin traducir: " + p.Nota);
            Console.WriteLine("ok  textos traducidos");
        }

        static void Idiomas(string dir)
        {
            var guardado = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "datos", "idioma.txt");
            if (File.Exists(guardado)) File.Delete(guardado);
            var v = new Ventana { Animar = false };
            v.Win.Show();
            Check(Visible(v, "idiomas"), "pregunta el idioma la primera vez");
            Foto(v, Path.Combine(dir, "idioma.png"));
            Boton(v, "idiomaEs");
            var antes = Textos(v.Win).ToList();
            Boton(v, "idioma"); Check(Visible(v, "idiomas"), "el boton abre el menu de idioma");
            Boton(v, "idiomaEn");
            Check(!Visible(v, "idiomas") && v.Win.Title == "Console reader" && File.ReadAllText(guardado) == "en", "elige ingles y lo guarda");
            for (int i = 0; i < 4; i++) { v.CambiarModo(i); SinEspanol(v, "modo " + i); if (i != 2) Foto(v, Path.Combine(dir, "en-" + i + ".png")); }
            foreach (var i in new[] { 0, 1 })
            {
                v.CambiarModo(i); v.AbrirPuntos(); Esperar(v, i == 0 ? "EDM-010 / 020" : "Series X");
                SinEspanol(v, "puntos " + i); Foto(v, Path.Combine(dir, "en-puntos-" + i + ".png"));
                Boton(v, "cerrarPuntos");
            }
            v.Win.Close();

            v = new Ventana { Animar = false };
            v.Win.Show();
            Check(!Visible(v, "idiomas") && Idioma.Ingles, "recuerda el idioma y no vuelve a preguntar");
            v.Win.Width = v.Win.MinWidth; v.Win.Height = v.Win.MinHeight; Foto(v, Path.Combine(dir, "en-minimo.png"));
            Boton(v, "idiomaEs");
            Check(Textos(v.Win).SequenceEqual(antes), "vuelve al espanol completo");
            v.Win.Close();
            var raros = Idioma.Faltan.Except(new[] { "PlayStation 5", "Xbox Series X", "Xbox Series S", "AARDVARK", "+", "−" }).ToList();
            Check(raros.Count == 0, "sin textos por traducir " + string.Join(" | ", raros));
        }

        static string Aviso(Ventana v) { return Visible(v, "velo") ? ((System.Windows.Controls.TextBlock)v.Win.FindName("avisoTitulo")).Text : ""; }
        static void EsperarAviso(Ventana v, string titulo, string que)
        {
            var fin = DateTime.UtcNow.AddSeconds(6);
            while (Aviso(v) != titulo && DateTime.UtcNow < fin) Turno(v);
            Check(Aviso(v) == titulo, que);
        }

        static void Autoprueba(string dir)
        {
            foreach (var ingles in new[] { false, true })
            {
                var v = new Ventana { Animar = false };
                v.Win.Show();
                Boton(v, ingles ? "idiomaEn" : "idiomaEs");
                Check(!Visible(v, "probar"), "sin Pico conectada no se ofrece la autoprueba");
                ((UIElement)v.Win.FindName("probar")).Visibility = Visibility.Visible;
                v.Win.Width = v.Win.MinWidth; v.Win.Height = v.Win.MinHeight;
                string l = ingles ? "en-" : "";
                Foto(v, Path.Combine(dir, l + "prueba-boton.png"));

                string manda = "";
                string[] contesta = { "#prueba abierto", "#error comando desconocido", null, "#prueba ok" };
                int n = 0;
                v.PicoSimulada = s =>
                {
                    manda += s + ";";
                    var r = contesta[n++];
                    if (r != null) v.Win.Dispatcher.BeginInvoke(new Action(() => { v.Received(r); if (r[1] == 'p') { v.Received("#linea esperando"); v.Received("#modo ps5"); } }));
                };
                Boton(v, "probar");
                EsperarAviso(v, Idioma.T("Probar la Pico y los cables"), "la autoprueba explica los pasos");
                Check(manda == "", "no envia nada antes de confirmar");
                Foto(v, Path.Combine(dir, l + "prueba-pasos.png")); if (ingles) SinEspanol(v, "autoprueba");
                Boton(v, "avisoSi"); EsperarAviso(v, Idioma.T("GP0 y GP1 no están unidos"), "cable suelto");
                Foto(v, Path.Combine(dir, l + "prueba-abierto.png")); if (ingles) SinEspanol(v, "cable suelto");
                Boton(v, "avisoSi"); EsperarAviso(v, Idioma.T("La Pico tiene un programa anterior"), "firmware anterior");
                Boton(v, "avisoSi"); EsperarAviso(v, Idioma.T("La Pico no contestó"), "Pico muda");
                Boton(v, "avisoSi"); EsperarAviso(v, Idioma.T("La Pico y los cables funcionan"), "autoprueba correcta");
                Foto(v, Path.Combine(dir, l + "prueba-ok.png")); if (ingles) SinEspanol(v, "autoprueba correcta");
                Boton(v, "avisoSi"); Turno(v);
                Check(!Visible(v, "velo") && manda == "!test;!test;!test;!test;", "la autoprueba termina y se puede repetir");
                v.Avisar("x", "y", "z", true);
                Check((string)((System.Windows.Controls.Button)v.Win.FindName("avisoNo")).Content == Idioma.T("Cancelar"), "los demas avisos conservan Cancelar");
                Boton(v, "avisoNo");
                v.PicoSimulada = null;
                v.Win.Close();
            }
            // Cada resultado que puede mandar el firmware tiene su propia explicacion.
            var titulos = new HashSet<string>();
            string t, x;
            foreach (Match m in Regex.Matches(File.ReadAllText("firmware\\main.py"), "return \"([a-z]+)\"(?: if [a-z_()]+ else \"([a-z]+)\")?"))
                foreach (var r in new[] { m.Groups[1].Value, m.Groups[2].Value }.Where(s => s.Length > 0 && s != "ps"))
                    { Check(Ventana.Diagnostico(r, out t, out x) == (r == "ok"), "resultado " + r); titulos.Add(t); }
            Ventana.Diagnostico(null, out t, out x);
            Check(titulos.Count == 6 && !titulos.Contains(t), "un texto por resultado");
            Idioma.Ingles = false;
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "datos", "idioma.txt"), "es");
        }

        static void Capturas(string dir)
        {
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            Idiomas(dir);
            Autoprueba(dir);
            var v = new Ventana { Animar = false };
            v.Win.Show();
            v.Db.LoadPs5("<errorCodes><errorCode><ErrorCode>80050000</ErrorCode><Description>Ejemplo: fallo en el regulador del APU. Revisa cortos en los condensadores del lado del APU.</Description></errorCode></errorCodes>");
            v.CambiarModo(0); Foto(v, Path.Combine(dir, "ps5.png"));
            v.Agregar(new Fila { Cuando = "errlog 0", Tipo = "Registro", Codigo = "80050000", Texto = v.Db.LookupPs5("80050000") });
            v.Agregar(new Fila { Cuando = "errlog 1", Tipo = "Registro", Codigo = "80C00140", Texto = v.Db.LookupPs5("80C00140") });
            Foto(v, Path.Combine(dir, "ps5-datos.png"));
            using (var w = new System.Net.WebClient { Encoding = Encoding.UTF8 })
            {
                w.Headers["User-Agent"] = "PicoConsolas/1.5"; var x = w.DownloadString(ErrorDb.XboxUrl);
                w.Headers["User-Agent"] = "PicoConsolas/1.5"; var p = w.DownloadString(ErrorDb.Ps5Url);
                v.Db.LoadXbox(x); v.Db.LoadPs5(p);
            }
            Console.WriteLine("listas reales: PS5 " + v.Db.Ps5Count + ", Xbox " + v.Db.XboxCount);
            v.CambiarModo(1);
            foreach (var l in new[] { "P,SMC,EB46,0", "P,SMC,E001,1200", "P,CPU,21,90", "P,OS,80070002,5000" }) v.Received(l);
            Foto(v, Path.Combine(dir, "xbox.png"));
            SinConexion(v);
            v.AbrirPuntos(); Esperar(v, "Series X"); Foto(v, Path.Combine(dir, "puntos-x.png")); Boton(v, "fotoTodo"); Foto(v, Path.Combine(dir, "puntos-x-todo.png"));
            var vista = ((System.Windows.Controls.Image)v.Win.FindName("foto")).RenderTransform;
            double antes = vista.Value.M11; Boton(v, "fotoMas"); double mas = vista.Value.M11; Boton(v, "fotoMenos");
            Check(mas > antes * 1.3 && Math.Abs(vista.Value.M11 - antes) < 0.001, "botones de zoom");
            ((UIElement)v.Win.FindName("lienzo")).RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent });
            Check(vista.Value.M11 > antes * 1.1, "zoom con la rueda");
            Boton(v, "fotoPuntos"); Check(vista.Value.M11 > 1, "volver a los puntos");
            v.CambiarModo(2); v.AbrirPuntos(); Esperar(v, "Series S"); Foto(v, Path.Combine(dir, "puntos-s.png")); Boton(v, "fotoTodo"); Foto(v, Path.Combine(dir, "puntos-s-todo.png"));
            v.CambiarModo(0); v.AbrirPuntos();
            var tabs = (System.Windows.Controls.StackPanel)v.Win.FindName("pestanas");
            for (int i = 0; i < tabs.Children.Count; i++)
            {
                ((System.Windows.Controls.RadioButton)tabs.Children[i]).IsChecked = true;
                Esperar(v, Placa.Todas.Where(x => !x.Xbox).ElementAt(i).Nombre);
                Foto(v, Path.Combine(dir, "puntos-ps5-" + i + ".png"));
            }
            ((FrameworkElement)v.Win.FindName("puntos")).Visibility = Visibility.Collapsed;
            v.CambiarModo(3); Foto(v, Path.Combine(dir, "uart.png"));
            v.CambiarModo(0); v.Win.Width = v.Win.MinWidth; v.Win.Height = v.Win.MinHeight;
            v.Avisar("¿Borrar el historial de la PS5?", "Los errores guardados en la consola se pierden para siempre. Léelos y guarda el reporte antes.", "Borrar historial", true, true);
            Foto(v, Path.Combine(dir, "aviso.png"));
            v.Win.Close();
        }

        public static int Run(string[] args)
        {
            try
            {
                Traducciones();
                Marcas();
                Check(Ps5Log.ParseCode("OK 00000000 80C00140 1234 FF:3A") == "80C00140", "codigo PS5");
                Check(Ps5Log.ParseCode("OK 00000000 FFFFFFFF FFFFFFFF:00") == null, "ranura vacia");
                Check(Ps5Log.ParseCode("NG E0000003:4A") == null, "respuesta NG");
                Check(!Ps5Log.IsFinal("errlog 0:DB") && Ps5Log.IsFinal("NG E0000003:4A"), "eco ignorado");

                var db = new ErrorDb();
                Check(db.LookupPs5("80C00140").Contains("Descarga"), "aviso sin base");
                db.LoadXbox("\"Console\",\"Type\",\"Code\",\"Bitmask\",\"IsError\",\"Name\",\"Description\"\n" +
                    "\"XOP\",\"SMC\",\"0xE001\",0xFFFF,1,\"V12_ONE\",\"a, \"\"b\"\"\"\n\"XSS,XSX\",\"SMC\",\"0xE001\",0xFFFF,1,\"V12_SERIES\",\n\"XOP\",\"SMC\",\"0xE002\",0xFFFF,1,\"V5\",\n");
                Check(db.LookupXbox("XSX", "SMC", 0xE001) == "FATAL: V12_SERIES", "prefiere el modelo elegido");
                Check(db.LookupXbox("XSX", "SMC", 0xE002).Contains("otro modelo: Xbox One]"), "avisa si es de otro modelo");
                Check(db.LookupXbox("XSX", "CPU", 0xE001).StartsWith("Código sin"), "no mezcla tipos");
                Check(ErrorDb.ParseCsv("a,\"b,\"\"c\"\"\"\r\n")[0][1] == "b,\"c\"", "CSV con comillas");
                Check(Throws(() => db.LoadPs5("<html/>")) && Throws(() => db.LoadXbox("")), "rechaza bases invalidas");

                Check(Board.FromInfo("Model: Raspberry Pi RP2\r\nBoard-ID: RPI-RP2\r\n") == Board.All[0], "detecta Pico");
                Check(Board.FromInfo("Board-ID: RP2350\r\n") == Board.All[1], "detecta Pico 2");
                var u = new byte[512];
                BitConverter.GetBytes(0x0A324655u).CopyTo(u, 0); BitConverter.GetBytes(0x9E5D5157u).CopyTo(u, 4);
                BitConverter.GetBytes(0xE48BFF56u).CopyTo(u, 28); BitConverter.GetBytes(0x0AB16F30u).CopyTo(u, 508);
                Check(Uf2.Check(u, Board.All[0]) == null && Uf2.Check(u, Board.All[1]) != null && Uf2.Check(new byte[512], Board.All[0]) != null, "valida UF2 y placa");

                var pico = new FakePico();
                var fw = Recursos.Leer("main.py");
                new RawRepl(pico).Upload(new Dictionary<string, byte[]> { { "modo.txt", Encoding.ASCII.GetBytes("xbox") }, { "main.py", fw } }, s => { });
                Check(pico.Files["main.py"].SequenceEqual(fw) && pico.Files["modo.txt"].Length == 4 && pico.Rebooted, "sube main.py completo y reinicia");
                var one = new Dictionary<string, byte[]> { { "main.py", fw } };
                var bad = new FakePico { Corrupt = true };
                Check(Throws(() => new RawRepl(bad).Upload(one, s => { })) && bad.Files.Count == 0, "copia corrupta no reemplaza main.py");
                Check(Throws(() => new RawRepl(new FakePico { Version = "(1, 22, 0, '')" }).Upload(one, s => { })), "rechaza MicroPython viejo");
                Console.WriteLine("puertos Pico ahora: [" + string.Join(",", PicoPort.Find()) + "]  BOOTSEL: " + (BootDrive.Find() != null));

                if (args.Length > 0) { Icono(Path.Combine(args[0], "icono.ico")); Capturas(args[0]); }
                Console.WriteLine("app: OK");
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
