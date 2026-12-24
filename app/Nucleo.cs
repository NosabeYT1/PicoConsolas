// Lector de diagnostico PS5 / Xbox con Raspberry Pi Pico.
// Se compila con el csc.exe que ya trae Windows (C# 5): ver compilar.bat
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;

[assembly: AssemblyTitle("Lector de consolas con Pico")]
[assembly: AssemblyVersion("1.5.0.0")]

namespace PicoConsolas
{
    // ------------------------------------------------------------------ Placa
    class Board
    {
        public string Name, Uf2Name, Sha256;
        public uint Family;

        public static readonly Board[] All =
        {
            new Board { Name = "Pico / Pico W (RP2040)", Family = 0xE48BFF56,
                Uf2Name = "RPI_PICO-20260824-v1.29.0.uf2",
                Sha256 = "e1160e602e277d85920adb5fe741435edccba9ba6ecadc85fdab75252eeff4e9" },
            new Board { Name = "Pico 2 / Pico 2 W (RP2350)", Family = 0xE48BFF59,
                Uf2Name = "RPI_PICO2-20260824-v1.29.0.uf2",
                Sha256 = "6bfc5d110f293870f60150468dfeec8aec5323b57415a0b9a86e6c334e876e93" },
        };

        public string Url { get { return "https://micropython.org/resources/firmware/" + Uf2Name; } }

        public static Board FromInfo(string info)
        {
            if (info.IndexOf("Board-ID: RPI-RP2", StringComparison.OrdinalIgnoreCase) >= 0) return All[0];
            if (info.IndexOf("Board-ID: RP2350", StringComparison.OrdinalIgnoreCase) >= 0) return All[1];
            return null;
        }
    }

    class BootDrive
    {
        public string Root;
        public Board Board;

        public static BootDrive Find()
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Removable || !d.IsReady) continue;
                    var info = Path.Combine(d.RootDirectory.FullName, "INFO_UF2.TXT");
                    if (!File.Exists(info)) continue;
                    var board = Board.FromInfo(File.ReadAllText(info));
                    if (board != null) return new BootDrive { Root = d.RootDirectory.FullName, Board = board };
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return null;
        }
    }

    static class Uf2
    {
        // Devuelve null si el archivo es valido para la placa, o el motivo si no lo es.
        public static string Check(byte[] data, Board board)
        {
            if (data.Length == 0 || data.Length % 512 != 0) return Idioma.T("El tamaño no corresponde a un UF2.");
            bool family = false;
            for (int i = 0; i < data.Length; i += 512)
            {
                if (BitConverter.ToUInt32(data, i) != 0x0A324655 ||
                    BitConverter.ToUInt32(data, i + 4) != 0x9E5D5157 ||
                    BitConverter.ToUInt32(data, i + 508) != 0x0AB16F30)
                    return Idioma.T("El archivo no es un UF2 válido.");
                if (BitConverter.ToUInt32(data, i + 28) == board.Family) family = true;
            }
            return family ? null : Idioma.T("Ese UF2 no es para ") + board.Name + ".";
        }

        public static string Sha(byte[] data)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2")));
        }
    }

    static class PicoPort
    {
        // Puertos COM de placas Raspberry Pi (VID 2E8A).
        public static List<string> Find()
        {
            var found = new List<string>();
            using (var q = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB\\\\VID_2E8A%' AND Name LIKE '%(COM%'"))
            using (var rows = q.Get())
                foreach (ManagementBaseObject o in rows)
                {
                    var m = Regex.Match(Convert.ToString(o["Name"]), @"\((COM\d+)\)");
                    if (m.Success) found.Add(m.Groups[1].Value);
                }
            return found;
        }
    }

    // --------------------------------------------------- Subida a MicroPython
    interface ILink
    {
        void Write(byte[] data);
        int Read(byte[] buffer, int timeoutMs); // 0 = nada llego a tiempo
    }

    class SerialLink : ILink, IDisposable
    {
        readonly SerialPort port;
        public SerialLink(string name)
        {
            port = new SerialPort(name, 115200) { DtrEnable = true, RtsEnable = true, WriteTimeout = 3000 };
            port.Open();
        }
        public void Write(byte[] data) { port.Write(data, 0, data.Length); }
        public int Read(byte[] buffer, int timeoutMs)
        {
            port.ReadTimeout = Math.Max(1, timeoutMs);
            try { return port.Read(buffer, 0, buffer.Length); }
            catch (TimeoutException) { return 0; }
        }
        public void Dispose() { try { port.Dispose(); } catch (IOException) { } }
    }

    class RawRepl
    {
        readonly ILink link;
        readonly List<byte> pending = new List<byte>();
        public RawRepl(ILink link) { this.link = link; }

        void Send(string s) { link.Write(Encoding.ASCII.GetBytes(s)); }

        string ReadUntil(string end, int timeoutMs)
        {
            var mark = Encoding.ASCII.GetBytes(end);
            var got = new List<byte>();
            var limit = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            var buf = new byte[1024];
            while (true)
            {
                while (pending.Count > 0)
                {
                    got.Add(pending[0]);
                    pending.RemoveAt(0);
                    if (got.Count >= mark.Length && got.Skip(got.Count - mark.Length).SequenceEqual(mark))
                        return Encoding.UTF8.GetString(got.ToArray(), 0, got.Count - mark.Length);
                }
                int left = (int)(limit - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) throw new TimeoutException(Idioma.T("La Pico no respondió (MicroPython)."));
                int n = link.Read(buf, Math.Min(left, 200));
                for (int i = 0; i < n; i++) pending.Add(buf[i]);
            }
        }

        void Enter()
        {
            for (int attempt = 0; ; attempt++)
            {
                Send("\r\x03\x03");
                Thread.Sleep(200);
                Send("\r\x01");
                try { ReadUntil("raw REPL; CTRL-B to exit\r\n>", 2000); return; }
                catch (TimeoutException) { if (attempt == 2) throw new InvalidOperationException(Idioma.T("Esta Pico tiene otro programa, sin MicroPython.\n\n1.  Desconéctala del USB.\n2.  Mantén presionado el botón BOOTSEL.\n3.  Conéctala y suelta el botón.\n4.  Pulsa «Flashear Pico». Eso borra el programa que tiene.")); }
            }
        }

        string Exec(string code)
        {
            // En trozos pequeños para no llenar el buffer USB de la Pico.
            for (int i = 0; i < code.Length; i += 256)
            {
                Send(code.Substring(i, Math.Min(256, code.Length - i)));
                Thread.Sleep(5);
            }
            Send("\x04");
            ReadUntil("OK", 5000);
            var stdout = ReadUntil("\x04", 10000);
            var stderr = ReadUntil("\x04", 5000);
            ReadUntil(">", 2000);
            if (stderr.Trim().Length > 0) throw new InvalidOperationException(Idioma.T("Error en la Pico: ") + stderr.Trim());
            return stdout;
        }

        // Sube los archivos, compara su SHA-256 y reinicia la Pico.
        public void Upload(IDictionary<string, byte[]> files, Action<string> log)
        {
            Enter();
            var version = Exec("import sys\nprint(sys.implementation.version)\n").Trim();
            log("MicroPython " + version);
            var m = Regex.Match(version, @"\((\d+), (\d+)");
            if (!m.Success || new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) < new Version(1, 26))
                throw new InvalidOperationException(Idioma.T("Hace falta MicroPython 1.26 o más nuevo. Entra en modo BOOTSEL y flashea de nuevo."));
            foreach (var f in files)
            {
                log(Idioma.T("Subiendo ") + f.Key + "...");
                Exec("import binascii\nf=open('tmp.new','wb')\n");
                for (int i = 0; i < f.Value.Length; i += 256)
                    Exec("f.write(binascii.unhexlify('" + BitConverter.ToString(f.Value, i,
                        Math.Min(256, f.Value.Length - i)).Replace("-", "") + "'))\n");
                Exec("f.close()\n");
                var sha = Exec("import hashlib\nprint(binascii.hexlify(hashlib.sha256(open('tmp.new','rb').read()).digest()).decode())\n").Trim();
                if (sha != Uf2.Sha(f.Value)) throw new InvalidOperationException(Idioma.T("La copia de ") + f.Key + Idioma.T(" no coincide. Intenta de nuevo."));
                Exec("import os\ntry:\n os.remove('" + f.Key + "')\nexcept OSError:\n pass\nos.rename('tmp.new','" + f.Key + "')\n");
            }
            Send("\x02"); // REPL normal
            Thread.Sleep(100);
            Send("\x04"); // reinicio suave: arranca main.py
        }
    }

    // --------------------------------------------------------------- Codigos
    class XboxCode
    {
        public string[] Consoles;
        public string Type, Name, Description;
        public ulong Code, Mask;
        public bool IsError;
    }

    class ErrorDb
    {
        public const string Ps5Url = "https://uartcodes.com/xml.php";
        public const string XboxUrl = "https://errors.xboxresearch.com/postcodes.csv";
        static string Missing { get { return Idioma.T("Descarga los códigos para ver su descripción."); } }

        Dictionary<string, string> ps5 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<XboxCode> xbox = new List<XboxCode>();
        public int Ps5Count { get { return ps5.Count; } }
        public int XboxCount { get { return xbox.Count; } }

        public void LoadPs5(string xml)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in XDocument.Parse(xml.TrimStart('\uFEFF', ' ', '\r', '\n')).Root.Elements("errorCode"))
            {
                var code = ((string)n.Element("ErrorCode") ?? "").Trim();
                if (code.Length > 0) map[code] = ((string)n.Element("Description") ?? "").Trim();
            }
            if (map.Count == 0) throw new InvalidDataException(Idioma.T("La base de PS5 llegó vacía."));
            ps5 = map;
        }

        public void LoadXbox(string csv)
        {
            var list = new List<XboxCode>();
            foreach (var r in ParseCsv(csv).Skip(1))
            {
                ulong code, mask;
                if (r.Count < 6 || !Hex(r[2], out code)) continue;
                if (!Hex(r[3], out mask)) mask = ulong.MaxValue;
                list.Add(new XboxCode
                {
                    Consoles = r[0].Split(',').Select(c => c.Trim()).ToArray(),
                    Type = r[1], Code = code, Mask = mask, IsError = r[4].Trim() == "1", Name = r[5],
                    Description = r.Count > 6 ? r[6] : ""
                });
            }
            if (list.Count == 0) throw new InvalidDataException(Idioma.T("La base de Xbox llegó vacía."));
            xbox = list;
        }

        static bool Hex(string s, out ulong v)
        {
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            return ulong.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
        }

        public static List<List<string>> ParseCsv(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c != '"') cell.Append(c);
                    else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
                else if (c == '\n')
                {
                    row.Add(cell.ToString()); cell.Clear();
                    rows.Add(row); row = new List<string>();
                }
                else if (c != '\r') cell.Append(c);
            }
            if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
            return rows;
        }

        public string LookupPs5(string code)
        {
            string d;
            if (ps5.Count == 0) return Missing;
            return ps5.TryGetValue(code, out d) ? d : Idioma.T("Código sin descripción conocida.");
        }

        public string LookupXbox(string console, string type, ulong code)
        {
            bool isError;
            return LookupXbox(console, type, code, out isError);
        }

        public string LookupXbox(string console, string type, ulong code, out bool isError)
        {
            ulong family = code & 0xFF00;
            isError = type == "SMC" && (family == 0xE000 || family == 0xE400);
            string severity = type == "SMC" ? SmcSeverity(code) : "";
            if (xbox.Count == 0) return severity + Missing;
            // Primero la entrada mas especifica de esta consola; si no hay, la de otra.
            var hits = xbox.Where(x => x.Type == type && (code & x.Mask) == (x.Code & x.Mask))
                .OrderByDescending(x => Bits(x.Mask)).ToList();
            var hit = hits.FirstOrDefault(x => x.Consoles.Contains(console) || x.Consoles.Contains("ALL"));
            string note = "";
            if (hit == null && (hit = hits.FirstOrDefault()) != null)
                note = Idioma.T("[dato de otro modelo: ") + string.Join(", ", hit.Consoles.Select(Modelo)) + "] ";
            if (hit != null) isError |= hit.IsError;
            if (hit == null) return severity + Idioma.T("Código sin descripción conocida.");
            return severity + note + hit.Name + (hit.Description.Length > 0 ? " - " + hit.Description : "");
        }

        static string Modelo(string sigla)
        {
            switch (sigla)
            {
                case "XOP": return "Xbox One";
                case "XOS": return "Xbox One S";
                case "XOX": return "Xbox One X";
                case "XSS": return "Series S";
                case "XSX": return "Series X";
                default: return sigla;
            }
        }

        static int Bits(ulong v) { int n = 0; while (v != 0) { v &= v - 1; n++; } return n; }

        static string SmcSeverity(ulong code)
        {
            switch (code & 0xFF00)
            {
                case 0xE000: return "FATAL: ";
                case 0xE400: return Idioma.T("TEMPERATURA: ");
                case 0xEA00: return "RESET: ";
                case 0xEB00: return Idioma.T("ARRANQUE: ");
                case 0xEC00: return Idioma.T("EN MARCHA: ");
                default: return "";
            }
        }
    }

    static class Ps5Log
    {
        // "OK 00000000 80C00140 ...:3A" -> 80C00140; null si la ranura esta vacia o no es un registro.
        public static string ParseCode(string line)
        {
            var text = Regex.Replace(line.Trim(), @":[0-9A-Fa-f]{2}$", "");
            var p = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3 || p[0] != "OK" || !Regex.IsMatch(p[2], "^[0-9A-Fa-f]{8}$")) return null;
            var code = p[2].ToUpperInvariant();
            return code == "FFFFFFFF" || code == "00000000" ? null : code;
        }

        public static bool IsFinal(string line) { return Regex.IsMatch(line, @"^(OK|NG)\b"); }
    }

    static class Recursos
    {
        public static byte[] Leer(string nombre)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(nombre))
            using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }
    }
}
