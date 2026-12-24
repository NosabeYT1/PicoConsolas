// Visor de fotos con zoom y arrastre. Las marcas se dibujan encima, siempre nitidas y del mismo tamano.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace PicoConsolas
{
    class Visor
    {
        const double Maximo = 6;
        readonly Canvas lienzo, marcas;
        readonly Image img;
        readonly MatrixTransform vista = new MatrixTransform();
        Placa placa;
        Rect? encuadre; // zona que se mantiene a la vista al cambiar de tamano; null si el usuario ya movio la foto
        Point agarre;

        public double Escala { get { return vista.Matrix.M11; } }

        public Visor(Canvas lienzo, Image img, Canvas marcas)
        {
            this.lienzo = lienzo; this.img = img; this.marcas = marcas;
            img.RenderTransform = vista;
            lienzo.SizeChanged += (s, e) => { if (encuadre.HasValue) Encuadrar(encuadre.Value); else Aplicar(vista.Matrix); };
            lienzo.MouseWheel += (s, e) => { Zoom(Math.Pow(1.0015, e.Delta), e.GetPosition(lienzo)); e.Handled = true; };
            lienzo.MouseLeftButtonDown += (s, e) => { if (img.Source != null) { agarre = e.GetPosition(lienzo); lienzo.CaptureMouse(); } };
            lienzo.MouseLeftButtonUp += (s, e) => lienzo.ReleaseMouseCapture();
            lienzo.MouseMove += (s, e) =>
            {
                if (!lienzo.IsMouseCaptured) return;
                var p = e.GetPosition(lienzo);
                var m = vista.Matrix;
                m.Translate(p.X - agarre.X, p.Y - agarre.Y);
                agarre = p; encuadre = null;
                Aplicar(m);
            };
        }

        public void Mostrar(BitmapSource foto, Placa p)
        {
            placa = p;
            img.Source = foto;
            marcas.Children.Clear();
            if (foto == null) return;
            img.Width = foto.PixelWidth; img.Height = foto.PixelHeight;
            VerPuntos();
        }

        public void VerPuntos() { if (img.Source != null) Encuadrar(placa.FocoEnVista(img.Width, img.Height)); }
        public void VerTodo() { if (img.Source != null) Encuadrar(new Rect(0, 0, img.Width, img.Height)); }
        public void Zoom(double f) { Zoom(f, new Point(lienzo.ActualWidth / 2, lienzo.ActualHeight / 2)); }

        double Minimo { get { return Math.Min(1, Math.Min(lienzo.ActualWidth / img.Width, lienzo.ActualHeight / img.Height)); } }

        void Zoom(double f, Point en)
        {
            if (img.Source == null) return;
            f = Math.Max(Minimo, Math.Min(Maximo, Escala * f)) / Escala;
            var m = vista.Matrix;
            m.ScaleAt(f, f, en.X, en.Y);
            encuadre = null;
            Aplicar(m);
        }

        void Encuadrar(Rect r)
        {
            encuadre = r;
            if (img.Source == null || lienzo.ActualWidth < 1 || lienzo.ActualHeight < 1) return;
            double k = Math.Min(Maximo, Math.Min(lienzo.ActualWidth / r.Width, lienzo.ActualHeight / r.Height));
            Aplicar(new Matrix(k, 0, 0, k, lienzo.ActualWidth / 2 - k * (r.X + r.Width / 2), lienzo.ActualHeight / 2 - k * (r.Y + r.Height / 2)));
        }

        // La foto nunca se despega del borde; si cabe entera, queda centrada.
        static double Sujetar(double pos, double foto, double hueco)
        {
            return foto <= hueco ? (hueco - foto) / 2 : Math.Max(hueco - foto, Math.Min(0, pos));
        }

        void Aplicar(Matrix m)
        {
            if (img.Source == null) return;
            m.OffsetX = Sujetar(m.OffsetX, img.Width * m.M11, lienzo.ActualWidth);
            m.OffsetY = Sujetar(m.OffsetY, img.Height * m.M22, lienzo.ActualHeight);
            vista.Matrix = m;
            Marcar(m);
        }

        void Marcar(Matrix m)
        {
            marcas.Children.Clear();
            if (placa.Marcas == null) return;
            var colores = new[] { placa.Gp0, placa.Gp1, placa.Gnd };
            var textos = new[] { placa.A0 + "  →  GP0", placa.A1 + "  →  GP1", placa.AGnd + "  →  GND" };
            var oscuro = new SolidColorBrush(Color.FromRgb(0x0B, 0x16, 0x1A));
            double rx = Math.Max(5, placa.Medio.Width * m.M11 + 4), ry = Math.Max(5, placa.Medio.Height * m.M11 + 4);
            bool redondo = placa.Medio.Width == placa.Medio.Height;
            // Primero todas las lineas, para que ninguna tape un aro o una etiqueta.
            for (int capa = 0; capa < 2; capa++)
                for (int i = 0; i < 3; i++)
                {
                    var c = m.Transform(placa.EnVista(placa.Marcas[i].En));
                    var v = placa.Marcas[i].Etiqueta;
                    var dir = v; dir.Normalize();
                    // La linea sale del borde de la marca: del aro, o del costado del rectangulo.
                    var borde = redondo ? dir * rx : new Vector(Math.Sign(v.X) * rx, 0);
                    var fin = c + v + borde;
                    if (c.Y >= 0 && c.Y <= lienzo.ActualHeight) fin.Y = Math.Max(16, Math.Min(lienzo.ActualHeight - 16, fin.Y));
                    var color = new SolidColorBrush(colores[i]);
                    if (capa == 0)
                    {
                        var a = c + borde;
                        marcas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = fin.X, Y2 = fin.Y, Stroke = oscuro, StrokeThickness = 5 });
                        marcas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = fin.X, Y2 = fin.Y, Stroke = color, StrokeThickness = 2.5 });
                        continue;
                    }
                    Contorno(c, rx + 1.5, ry + 1.5, redondo, oscuro, 6); Contorno(c, rx, ry, redondo, color, 3);
                    var etiqueta = new Border { Background = oscuro, BorderBrush = color, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 3, 9, 4),
                        Child = new TextBlock { Text = textos[i], Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold } };
                    etiqueta.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    var t = etiqueta.DesiredSize;
                    Canvas.SetLeft(etiqueta, v.X < 0 ? fin.X - t.Width : v.X > 0 ? fin.X : fin.X - t.Width / 2);
                    Canvas.SetTop(etiqueta, fin.Y - t.Height / 2);
                    marcas.Children.Add(etiqueta);
                }
        }

        void Contorno(Point c, double rx, double ry, bool redondo, Brush b, double grosor)
        {
            var e = new Rectangle { Width = 2 * rx, Height = 2 * ry, RadiusX = redondo ? rx : 5, RadiusY = redondo ? ry : 5, Stroke = b, StrokeThickness = grosor };
            Canvas.SetLeft(e, c.X - rx); Canvas.SetTop(e, c.Y - ry);
            marcas.Children.Add(e);
        }
    }
}
