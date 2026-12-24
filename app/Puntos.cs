// Fotos de los puntos de soldadura de cada placa.
// Las de iFixit (CC BY-NC-SA) y las de las guias de PS5 no van en el .exe: se cargan de su sitio de origen con su credito.
// Sobre las de iFixit la app dibuja sus propias marcas; por eso solo se usan si la huella SHA-256 es la de la foto revisada.
// El esquema de Xbox viene de PicoDurangoPOST (MIT), va incluido y sirve de respaldo sin conexion.
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PicoConsolas
{
    // Un punto sobre la foto original: donde esta y hacia donde sale su etiqueta (en pixeles de pantalla).
    class Marca
    {
        public Point En;
        public Vector Etiqueta;
        public Marca(double x, double y, double dx, double dy) { En = new Point(x, y); Etiqueta = new Vector(dx, dy); }
    }

    class Placa
    {
        public string Nombre, Archivo, Url, Sha256, Autor, Pagina, Nota;
        public string Guia, GuiaPagina;         // de donde sale la posicion de los puntos, si no es de la misma foto
        public bool Xbox, Incluida;
        public int SoloModo = -1;
        public Int32Rect Recorte, Foco;         // zona util de la foto y zona que se ve al abrir
        public bool Girar;                      // 180 grados, para que se lea lo impreso en la placa
        public Marca[] Marcas;                  // GP0, GP1 y GND
        public Size Medio;                      // medio ancho y medio alto del punto en la foto; si son iguales es redondo
        public Placa Respaldo;                  // se usa si esta foto no carga o cambio
        public Color Gp0 = Cables[0], Gp1 = Cables[1], Gnd = Cables[2]; // color con que se marca cada punto
        public string A0, A1, AGnd;

        // El mismo color para el mismo cable en toda la app.
        public static readonly Color[] Cables = { Color.FromRgb(0x62, 0xAE, 0xFF), Color.FromRgb(0xFF, 0xB8, 0x4D), Color.FromRgb(0xE9, 0xEF, 0xF1) };

        static readonly Color Naranja = Color.FromRgb(0xFF, 0x7F, 0x27), Azul = Color.FromRgb(0x1E, 0xA0, 0xF0), Lima = Color.FromRgb(0xB5, 0xE6, 0x1D),
            Gris = Color.FromRgb(0x8C, 0x8C, 0x8C), Rojo = Color.FromRgb(0xB0, 0x12, 0x2B), Negro = Colors.Black, Amarillo = Color.FromRgb(0xFF, 0xE6, 0x00), Ambar = Color.FromRgb(0xFF, 0x9E, 0x1B);
        const string Cst = "https://consoleservicetool.com/assets/img/sony/ps5/", CstPagina = "https://consoleservicetool.com/tsb/sony/playstation5/uart/gettingstarted",
            Durango = "https://github.com/xboxoneresearch/PicoDurangoPOST", Ifixit = "https://www.ifixit.com/", IfixitFotos = "https://guide-images.cdn.ifixit.com/igi/";

        static Placa DeGuia(string nombre, string archivo, string sha, string nota)
        {
            return new Placa { Nombre = nombre, Archivo = archivo, Url = Cst + archivo, Sha256 = sha, Autor = "ConsoleServiceTool", Pagina = CstPagina, Nota = nota,
                Gp0 = Naranja, Gp1 = Azul, Gnd = Lima, A0 = "RX", A1 = "TX", AGnd = "GND" };
        }

        static Placa Esquema(Int32Rect recorte)
        {
            return new Placa { Xbox = true, Incluida = true, Archivo = "puntos_xbox.jpg", Recorte = recorte, Autor = "ACE Console Repairs / PicoDurangoPOST (MIT)", Pagina = Durango,
                Nota = "No se pudo cargar la foto grande, así que este es el esquema incluido, de menor calidad. El pin 1 (amarillo) es SCL.",
                Gp0 = Ambar, Gp1 = Amarillo, Gnd = Negro, A0 = "SDA, pin 3", A1 = "SCL, pin 1", AGnd = "GND, pin 2" };
        }

        static Placa DeIfixit(string nombre, string foto, string sha, string pagina, Int32Rect recorte, Int32Rect foco, Size medio, string nota, Placa respaldo, params Marca[] marcas)
        {
            return new Placa { Nombre = nombre, Archivo = "ifixit_" + foto + ".jpg", Url = IfixitFotos + foto + ".full", Sha256 = sha, Autor = "iFixit (CC BY-NC-SA)", Pagina = Ifixit + pagina,
                Guia = respaldo.Xbox ? "PicoDurangoPOST" : respaldo.Autor, GuiaPagina = respaldo.Pagina, Xbox = respaldo.Xbox, Recorte = recorte, Foco = foco, Medio = medio,
                Nota = nota, Respaldo = respaldo, Marcas = marcas, A0 = respaldo.A0, A1 = respaldo.A1, AGnd = respaldo.AGnd };
        }

        const string Igual = "La foto dice CH341 porque se hizo para otro adaptador. Con la Pico, guíate por los colores.";

        public static readonly Placa[] Todas = Crear();

        static Placa[] Crear()
        {
            var x = DeIfixit("Series X", "Aiba2bbEYuAMxYKP", "d85fa0570e1e014191a42e30af97230d2942cd918cfb0cf2c4c15c0c311027bc", "Teardown/Xbox+Series+X+Teardown/138451",
                new Int32Rect(1500, 1000, 3600, 3100), new Int32Rect(2560, 2810, 800, 460), new Size(48, 17),
                "Conector J8, marcado «I2C» en la placa que tiene los puertos USB. Los recuadros de colores son de iFixit y no tienen que ver con la conexión.",
                Esquema(new Int32Rect(700, 342, 547, 408)), new Marca(2890, 3070, -74, 34), new Marca(2890, 3005, -74, -30), new Marca(3018, 3005, 78, -24));
            x.SoloModo = 1;
            var s = DeIfixit("Series S", "pxvKmloNYOLkTiMR", "4743be1b1d762aececf7361b9df317400bd6eb76cb950f492ed6df821149a505", "Guide/Xbox+Series+S+Motherboard+Replacement/141305",
                new Int32Rect(1800, 50, 2992, 2600), new Int32Rect(3130, 60, 760, 430), new Size(46, 16),
                "Conector J404, marcado «DEBUG SMBUS», en la cara del SSD. La foto está girada para que se lea lo impreso.",
                Esquema(new Int32Rect(612, 0, 556, 320)), new Marca(3564, 246, -74, 34), new Marca(3564, 306, -74, -30), new Marca(3445, 306, 78, -24));
            s.SoloModo = 2; s.Girar = true;
            var e30 = DeGuia("EDM-030", "EDM_03x_UART.png", "eaeb042f3fcb1d56c300ef10cc7c76c0af72f86d33da038118b87ec25f1bbc9d", Igual);
            e30.Foco = new Int32Rect(200, 200, 600, 320);
            return new[]
            {
                DeIfixit("EDM-010 / 020", "KuOg61TARBtTJiee", "862cea8ddef37d485ee2f7af6e3930747e51f3eefd188115307b875b502c6b18", "Teardown/PlayStation+5+Teardown/138280",
                    new Int32Rect(500, 400, 2800, 2100), new Int32Rect(690, 880, 800, 430), new Size(17, 17), "Son los tres puntos de la columna derecha, junto al módulo Wi-Fi.",
                    DeGuia("EDM-010 / 020", "EDM_010_020_UART.png", "585f82688bd20e1c6bf153ce802b5d77d7c29d0f634f5a2d6e3afe5b9b975c2a", Igual),
                    new Marca(953, 1147, 76, 34), new Marca(953, 1093, 76, 0), new Marca(953, 1040.5, 76, -34)),
                e30,
                DeIfixit("EDM-040", "mWMDIgvy1v2egqKH", "0e6a4371ec35691feec74b9c20c7741e2b545a5b98c1767531c9721338dfba00", "Guide/How+to+Apply+Liquid+Metal+in+a+PlayStation+5+Slim/170504",
                    new Int32Rect(0, 700, 2400, 1750), new Int32Rect(0, 1220, 800, 450), new Size(17, 17), "La foto es de una PS5 Slim con esta misma disposición. Compara que tu placa se vea igual antes de soldar.",
                    DeGuia("EDM-040", "EDM_04x_UART.png", "e12134c8f52d68ec3ad2ea1df42bb564d5ca08878f94ee79cfe41087d5733cf4", Igual),
                    new Marca(255, 1424, -44, -62), new Marca(196, 1424, -44, 14), new Marca(313, 1482, 0, 58)),
                new Placa { Nombre = "EDM-051 / 052", Archivo = "EDM-050.jpg", Url = "https://consoletherapy.co.uk/wp-content/uploads/2026/12/EDM-050.jpg", Sha256 = "cbb88d64faba7c93e1a7f00dbf92d1d53cd591f355a1d210fa72b4fa9181d3ad",
                    Autor = "Console Therapy", Pagina = "https://consoletherapy.co.uk/support/how-to-repair-a-faulty-ps5-with-uart/",
                    Nota = "Sin confirmar: otra guía usa en estas placas los puntos de la EDM-040, con TX y RX al revés. Si no hay respuesta, intercambia esos dos cables.",
                    Gp0 = Gris, Gp1 = Rojo, Gnd = Negro, A0 = "RX", A1 = "TX", AGnd = "GND" },
                x, s,
            };
        }

        // Recorta y gira la foto. Se puede llamar desde cualquier hilo.
        public BitmapSource Abrir(byte[] data)
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.StreamSource = new MemoryStream(data);
            b.EndInit();
            BitmapSource r = b;
            if (Recorte.HasArea) r = new CroppedBitmap(r, Recorte);
            if (Girar) r = new TransformedBitmap(r, new RotateTransform(180));
            if (r != b) r = new WriteableBitmap(r); // copia solo la zona util y suelta la foto completa
            r.Freeze();
            return r;
        }

        // De la foto original a la zona que se muestra.
        public Point EnVista(Point p)
        {
            var q = new Point(p.X - Recorte.X, p.Y - Recorte.Y);
            return Girar ? new Point(Recorte.Width - q.X, Recorte.Height - q.Y) : q;
        }

        public Rect FocoEnVista(double ancho, double alto)
        {
            if (!Foco.HasArea) return new Rect(0, 0, ancho, alto);
            return new Rect(EnVista(new Point(Foco.X, Foco.Y)), EnVista(new Point(Foco.X + Foco.Width, Foco.Y + Foco.Height)));
        }
    }
}
