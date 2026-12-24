"""Prueba firmware/main.py en un PC con modulos de MicroPython simulados."""
import os, sys, time, types, tempfile

t = [0]
time.ticks_ms = lambda: t[0]
time.ticks_us = lambda: t[0] * 1000
time.ticks_diff = lambda a, b: a - b
time.sleep_ms = lambda n: None
levels = {1: 0}
uarts = []

class Pin:
    IN, PULL_DOWN, PULL_UP, ALT, ALT_UART = 0, 1, 2, 3, 4
    mode = {}
    def __init__(self, n, *a):
        self.n = n
        if a: self.init(*a)
    OUT = 5
    def init(self, mode, pull=None, alt=None, value=None):
        Pin.mode[self.n] = mode
        if fis: fis.set(self.n, mode, pull, value)
    def value(self, v=None):
        if fis: return fis.read(self.n) if v is None else fis.set(self.n, Pin.OUT, None, v)
        return levels.get(self.n, 0)

class Fisica:
    """Dos pines de verdad: resistencias, puente, voltaje externo y errata E9 de la Pico 2."""
    def __init__(self, puente=True, ext={}, e9=False, rota=None, ruido=False):
        self.puente, self.ext, self.e9, self.rota, self.ruido = puente, ext, e9, rota, ruido
        self.pin = {0: (Pin.IN, None, None), 1: (Pin.IN, None, None)}
        self.carga = {0: 1, 1: 1}      # venian en alto: el peor caso para E9
        self.empujo = False
    def grupo(self, n): return (0, 1) if self.puente else (n,)
    def set(self, n, mode, pull, value):
        self.pin[n] = (mode, pull, value)
        if mode in (Pin.OUT, Pin.ALT): self.empujo = True
        assert not all(self.pin[k][0] == Pin.OUT for k in (0, 1)), "dos salidas a la vez"
        for k in (0, 1): self.read(k)
    def read(self, n, ie=True):
        g = self.grupo(n)
        fuerte = [self.ext[k] for k in g if k in self.ext] + [self.pin[k][2] for k in g if self.pin[k][0] == Pin.OUT and k != self.rota]
        tira = [self.pin[k][1] for k in g]
        if fuerte: v = fuerte[0]
        elif Pin.PULL_UP in tira: v = 1
        elif Pin.PULL_DOWN in tira: v = 1 if self.e9 and ie and self.carga[n] else 0
        else: v = self.carga[n]
        for k in g: self.carga[k] = v
        return v
fis = None

class Mem:
    def __setitem__(self, dir, v):
        base = 0x40038000 if "RP2350" in sys.implementation._machine else 0x4001C000
        assert v == 0x40 and dir - base in (0x3004, 0x3008, 0x2004, 0x2008), hex(dir)
        if fis and dir - base > 0x3000: fis.read((dir - base - 0x3004) // 4, ie=False)

class UART:
    def __init__(self, i, baud, tx, rx, **k):
        assert (i, tx.n, rx.n) == (0, 0, 1)
        Pin.mode[0] = Pin.ALT
        if fis: fis.empujo = True
        self.baud, self.tx, self.rx = baud, b"", b""; uarts.append(self)
    def any(self): return len(self.rx)
    def read(self): d, self.rx = self.rx, b""; return d or None
    def write(self, s):
        assert Pin.mode[0] == Pin.ALT; self.tx += s.encode() if isinstance(s, str) else s
        if fis and fis.puente: self.rx += s[:-1] if fis.ruido else s
    def flush(self): assert Pin.mode[0] == Pin.ALT
    def deinit(self): self.dead = True

class I2CTarget:
    IRQ_WRITE_REQ, IRQ_END_WRITE = 8, 32
    last = None
    def __init__(self, i, addr, **k): assert addr == 0x38; I2CTarget.last = self
    def irq(self, h=None, trigger=0, hard=False):
        if h: assert hard; self.h = h
        return self
    def flags(self): return self.f
    def readinto(self, b): b[0] = self.b; return 1
    def deinit(self): pass
    def tx(self, *data):
        for d in data: self.f, self.b = 8, d; self.h(self)
        self.f = 32; self.h(self)

sys.modules["machine"] = types.SimpleNamespace(Pin=Pin, UART=UART, I2CTarget=I2CTarget, mem32=Mem())
sys.implementation._machine = "Raspberry Pi Pico with RP2040"
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = open(os.path.join(root, "firmware", "main.py"), encoding="utf-8").read()
fw = {"__name__": "fw"}
exec(compile(src, "main.py", "exec"), fw)
lines = []
fw["out"] = lines.append
os.chdir(tempfile.mkdtemp())

def spin(app, ms):
    for _ in range(ms): t[0] += 1; app.mode.poll()
def got():
    r = lines[:]; lines.clear(); return r

app = fw["App"]()
assert got() == ["#linea esperando", "#modo ps5"]
app.command("errlog 0"); assert got() == ["#error sin-linea"]
levels[1] = 1; spin(app, 30); assert not uarts          # no activa TX por un pulso corto
levels[1] = 0; spin(app, 5); levels[1] = 1; spin(app, 60)
assert got() == ["#linea activa"] and uarts[-1].baud == 115200
assert Pin.mode[0] == Pin.IN                              # TX suelto mientras no envia
app.command("errlog 0"); assert uarts[-1].tx == b"errlog 0:DB\n" and Pin.mode[0] == Pin.IN
app.command("errlog clear:B2"); assert uarts[-1].tx.endswith(b"errlog clear:B2\n")
uarts[-1].rx = b"\x00OK 00000000 80C0"; spin(app, 3)
uarts[-1].rx = b"0140 FF:3A\r\n"; spin(app, 3)
assert got() == ["<OK 00000000 80C00140 FF:3A"]
levels[1] = 0; spin(app, 600); assert got() == ["#linea esperando"] and uarts[-1].dead
app.command("!force"); spin(app, 900); assert got() == ["#linea activa"]

app.command("!mode uart 9600"); assert uarts[-1].baud == 9600
uarts[-1].rx = b"hola\xff"; spin(app, 250); assert got()[-1] == "<hola\\xff"
app.command("hola"); assert uarts[-1].tx == b"hola\n"
app.command("!mode uart 5"); assert got()[-1].startswith("#error")
app.command("x")                                          # sin modo: no revienta

app.command("!mode xbox"); assert got() == ["#linea escuchando", "#modo xbox"]
bus = I2CTarget.last
bus.tx(0x04, 0x01)                                        # configuracion: no es codigo
bus.tx(0x20, 0x1, 0x0, 0x0, 0xE, 0x71); spin(app, 1)
assert got() == ["P,SMC,E001,0"]
t[0] += 10
bus.tx(0x20, 6, 4, 0xB, 0xE, 0x71, 0x20, 1, 2, 0, 0, 0x11); spin(app, 1)  # dos paquetes juntos
r = got(); assert [x.split(",")[1:3] for x in r] == [["SMC", "EB46"], ["CPU", "21"]], r
bus.tx(0x20, 7, 0, 0, 8, 0xF2); bus.tx(0x20, 0, 0, 0, 0, 0xF0); bus.tx(0x20, 2, 0, 0, 0, 0xF1); spin(app, 1)
assert got()[0].startswith("P,OS,80070002,")             # codigo de 32 bits en dos partes
bus.tx(0x20, 5, 0, 0, 0, 0xF2); bus.tx(0x20, 1, 0, 0, 0, 0x31); spin(app, 1)
r = got(); assert [x.split(",")[1:3] for x in r] == [["OS", "50000"], ["SP", "1"]], r
for _ in range(3000): bus.tx(0x20)
spin(app, 1); assert "#error datos perdidos" in got()
bus.tx(0x20, 1, 0, 0, 0xE, 0x71); spin(app, 1); assert got()[-1].startswith("P,SMC,E001,")

app2 = fw["App"](); assert got()[-1] == "#modo xbox"      # recuerda el modo
app2.command("!id"); assert got() == ["#id lector-consolas 1.2 modo=xbox"]

# Autoprueba, en Pico y Pico 2
for maquina, e9 in (("Raspberry Pi Pico with RP2040", False), ("Raspberry Pi Pico 2 with RP2350", True)):
    sys.implementation._machine = maquina
    for espera, empuja, kw in (
            ("ok", True, {}), ("abierto", True, dict(puente=False)), ("pin", True, dict(rota=0)), ("pin", True, dict(rota=1)),
            ("datos", True, dict(ruido=True)),
            ("externo", False, dict(ext={1: 1}, puente=False)), ("externo", False, dict(ext={0: 1})),
            ("tierra", False, dict(ext={1: 0}, puente=False)), ("tierra", False, dict(ext={0: 0}))):
        for modo in ("ps5", "xbox", "uart 9600"):
            fis = None; app2.command("!mode " + modo); got()
            fis = Fisica(e9=e9, **kw)
            r = fw["self_test"]()
            assert r == espera and fis.empujo == empuja, (maquina, modo, kw, r, fis.empujo)
            if "ext" not in kw: assert fis.carga == {0: 0, 1: 0}   # pines descargados al terminar
            app2.command("!test"); r = got()
            assert r[0] == "#prueba " + espera and r[-1] == "#modo " + modo and app2.mode, r
print("firmware: OK")
