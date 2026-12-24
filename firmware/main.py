# Lector de diagnostico PS5 / Xbox para Raspberry Pi Pico (MicroPython >= 1.26)
#
#   PS5   : UART0  TX=GP0 (pin 1)  RX=GP1 (pin 2)   115200 8N1
#   Xbox  : I2C0   SDA=GP0 (pin 1) SCL=GP1 (pin 2)  la Pico imita un MAX6958 (0x38)
#   uart  : mismos pines que PS5, velocidad libre
#
# Protocolo USB (lineas de texto):
#   PC -> Pico   !id | !mode ps5 | !mode xbox | !mode uart 115200 | !force | !test | !bootsel
#                cualquier otra linea se envia por el UART (en PS5 se agrega el checksum)
#   Pico -> PC   #...   estado
#                #prueba ok|externo|tierra|abierto|pin|datos   resultado de !test
#                <...   linea recibida por UART
#                P,<tipo>,<codigo hex>,<microsegundos desde el codigo anterior>
import sys
import time
import select
from array import array
from machine import Pin, UART, mem32

VERSION = "1.2"
CFG = "modo.txt"
PIN_TX, PIN_RX = 0, 1
PIN_SDA, PIN_SCL = 0, 1
MAX6958 = 0x38


def out(s):
    sys.stdout.write(s + "\n")


def with_checksum(cmd):
    if len(cmd) > 3 and cmd[-3] == ":":
        try:
            int(cmd[-2:], 16)
            return cmd
        except ValueError:
            pass
    return "%s:%02X" % (cmd, sum(cmd.encode()) & 0xFF)


def printable(raw):
    return "".join(chr(b) if 32 <= b < 127 else "\\x%02x" % b for b in raw)


class UartMode:
    def __init__(self, baud, ps5):
        self.baud = baud
        self.ps5 = ps5
        self.uart = None
        self.buf = bytearray()
        self.last_rx = 0
        self.since = None
        self.forced = False
        self.idle_pins()
        if ps5:
            out("#linea esperando")
        else:
            self.start()

    def idle_pins(self):
        # Sin consola encendida no se empuja 3.3 V hacia ella: TX queda como entrada.
        self.tx_pin = Pin(PIN_TX, Pin.IN)
        self.rx_pin = Pin(PIN_RX, Pin.IN, Pin.PULL_DOWN)

    def start(self):
        self.uart = UART(0, self.baud, tx=Pin(PIN_TX), rx=Pin(PIN_RX),
                         rxbuf=2048, timeout=0)
        self.release_tx()
        self.since = None
        out("#linea activa")

    def release_tx(self):
        # GP0 se comparte con SDA de la Xbox: TX solo se empuja mientras se envia.
        self.tx_pin.init(Pin.IN, Pin.PULL_UP)

    def force(self):
        self.forced = True
        if self.uart is None:
            self.start()

    def send(self, line):
        if self.uart is None:
            out("#error sin-linea")
            return
        if self.ps5:
            line = with_checksum(line)
        self.tx_pin.init(Pin.ALT, alt=Pin.ALT_UART)
        try:
            self.uart.write(line + "\n")
            self.uart.flush()
        except OSError:
            out("#error no se pudo enviar")
        finally:
            self.release_tx()

    def flush(self):
        if self.buf:
            out("<" + printable(self.buf))
            self.buf = bytearray()

    def poll(self):
        now = time.ticks_ms()
        if self.uart is None:
            # TX de la PS5 en reposo esta en alto: 50 ms seguidos = consola presente.
            if self.rx_pin.value():
                if self.since is None:
                    self.since = now
                elif time.ticks_diff(now, self.since) > 50:
                    self.start()
            else:
                self.since = None
            return
        data = self.uart.read() if self.uart.any() else None
        if data:
            self.last_rx = now
            for b in data:
                if b == 0:
                    continue  # basura al conectar o desconectar
                if b == 10 or b == 13:
                    self.flush()
                else:
                    self.buf.append(b)
                    if len(self.buf) >= 512:
                        self.flush()
        elif self.buf and time.ticks_diff(now, self.last_rx) > 200:
            self.flush()
        if self.ps5 and not self.forced:
            # RX en bajo mas de 500 ms: la consola perdio energia, se suelta TX.
            if self.rx_pin.value():
                self.since = None
            elif self.since is None:
                self.since = now
            elif time.ticks_diff(now, self.since) > 500:
                self.close()
                self.since = None
                out("#linea esperando")

    def close(self):
        if self.uart:
            self.uart.deinit()
            self.uart = None
        self.idle_pins()


class PostDecoder:
    """Convierte escrituras al MAX6958 en codigos POST.

    Logica basada en PicoDurangoPOST (MIT, (c) 2025 Xbox One Research Project).
    """
    FLAVORS = {0x10: "CPU", 0x30: "SP", 0x70: "SMC", 0xF0: "OS"}
    INDEX = {1: 0, 2: 1, 4: 2, 8: 3}

    def __init__(self, emit):
        self.emit = emit
        self.reset()

    def reset(self):
        self.reg = -1
        self.word = 0
        self.words = [0, 0, 0, 0]
        self.flavor = None
        self.cont = False

    def end(self):
        self.reg = -1
        self.word = 0

    def byte(self, b, t):
        r = self.reg
        # Tras 0x24 (o 0x05) puede empezar otro paquete dentro de la misma transaccion.
        if r == -1 or r == 0x05 or r >= 0x25:
            self.reg = b
            return
        if 0x20 <= r <= 0x23:
            self.word |= (b & 0x0F) << (4 * (r - 0x20))
        elif r == 0x24:
            self.segment(b, self.word, t)
            self.word = 0
        self.reg = r + 1

    def segment(self, seg, word, t):
        flavor = seg & 0xF0
        index = seg & 0x0F
        if index == 0:
            if self.flavor == flavor:
                self.cont = True
            return
        if index not in self.INDEX:
            return
        if self.flavor is not None and not (self.cont and self.flavor == flavor):
            self.push(t)
        self.words[self.INDEX[index]] = word
        self.flavor = flavor
        self.cont = False
        if index == 1:
            self.push(t)

    def push(self, t):
        w = self.words
        code = w[0] | w[1] << 16 | w[2] << 32 | w[3] << 48
        self.emit(self.FLAVORS.get(self.flavor, "%02X" % self.flavor), code, t)
        self.words = [0, 0, 0, 0]
        self.flavor = None
        self.cont = False


RING = 2048  # potencia de 2


class XboxMode:
    def __init__(self):
        from machine import I2CTarget
        self.prev = None
        self.decoder = PostDecoder(self.emit)
        self.data = array("H", [0] * RING)
        self.time = array("I", [0] * RING)
        self.pos = array("I", [0, 0])  # escritura, lectura
        self.lost = array("I", [0])
        self.i2c = I2CTarget(0, MAX6958, scl=Pin(PIN_SCL), sda=Pin(PIN_SDA))
        self.i2c.irq(self.make_handler(I2CTarget.IRQ_END_WRITE),
                     trigger=I2CTarget.IRQ_WRITE_REQ | I2CTarget.IRQ_END_WRITE,
                     hard=True)
        out("#linea escuchando")

    def make_handler(self, end_flag):
        data, stamp, pos, lost = self.data, self.time, self.pos, self.lost
        one = bytearray(1)
        ticks = time.ticks_us

        # IRQ "dura": aqui no se puede reservar memoria.
        def handler(target):
            w = pos[0]
            nxt = (w + 1) & (RING - 1)
            if target.irq().flags() & end_flag:
                value = 0x100
            else:
                target.readinto(one)
                value = one[0]
            if nxt == pos[1]:
                lost[0] = 1
                return
            data[w] = value
            stamp[w] = ticks()
            pos[0] = nxt
        return handler

    def emit(self, flavor, code, t):
        delta = 0 if self.prev is None else time.ticks_diff(t, self.prev)
        self.prev = t
        out("P,%s,%X,%d" % (flavor, code, delta))

    def force(self):
        pass

    def send(self, line):
        out("#error el modo xbox solo escucha")

    def poll(self):
        pos = self.pos
        while pos[1] != pos[0]:
            r = pos[1]
            v = self.data[r]
            if v == 0x100:
                self.decoder.end()
            else:
                self.decoder.byte(v, self.time[r])
            pos[1] = (r + 1) & (RING - 1)
        if self.lost[0]:
            self.lost[0] = 0
            self.decoder.reset()
            out("#error datos perdidos")

    def close(self):
        self.i2c.deinit()


def read_pulled_down(a, b):
    """Lee GP0 y GP1 con su resistencia interna a GND.

    En la Pico 2 (errata RP2350-E9) un pin que estuvo en alto puede quedarse arriba solo:
    se apaga la entrada un momento para que baje. Un voltaje externo si se mantiene.
    """
    pads = 0x40038000 if "RP2350" in sys.implementation._machine else 0x4001C000
    a.init(Pin.IN, Pin.PULL_DOWN)
    b.init(Pin.IN, Pin.PULL_DOWN)
    for alias in (0x3000, 0x2000):  # borrar y volver a poner el bit IE
        for n in (PIN_TX, PIN_RX):
            mem32[pads + alias + 4 + 4 * n] = 0x40
        time.sleep_ms(2)
    return a.value(), b.value()


def drives(src, dst):
    """True si dst sigue a src en contra de la resistencia interna de dst."""
    dst.init(Pin.IN, Pin.PULL_DOWN)
    src.init(Pin.OUT, value=1)
    time.sleep_ms(2)
    high = dst.value()
    dst.init(Pin.IN, Pin.PULL_UP)
    src.value(0)
    time.sleep_ms(2)
    low = dst.value()
    src.init(Pin.IN, None)
    return high == 1 and low == 0


def uart_loop():
    uart = UART(0, 115200, tx=Pin(PIN_TX), rx=Pin(PIN_RX), rxbuf=512, timeout=0)
    try:
        time.sleep_ms(2)
        uart.read()  # basura del arranque
        for start in range(0, 256, 64):
            block = bytes(range(start, start + 64))
            uart.write(block)
            uart.flush()
            time.sleep_ms(3)
            if uart.read() != block:
                return False
        return True
    except OSError:
        return False
    finally:
        uart.deinit()


def self_test():
    """Autoprueba con GP0 y GP1 unidos por un cable, sin consola."""
    a, b = Pin(PIN_TX, Pin.IN), Pin(PIN_RX, Pin.IN)
    try:
        # Primero solo se escucha: si algo externo manda en los pines no se empuja nada.
        if any(read_pulled_down(a, b)):
            return "externo"
        a.init(Pin.IN, Pin.PULL_UP)
        b.init(Pin.IN, Pin.PULL_UP)
        time.sleep_ms(2)
        if not (a.value() and b.value()):
            return "tierra"
        ida, vuelta = drives(a, b), drives(b, a)
        if not ida and not vuelta:
            return "abierto"
        if not ida or not vuelta:
            return "pin"
        return "ok" if uart_loop() else "datos"
    finally:
        read_pulled_down(a, b)  # deja los pines descargados


def make_mode(text):
    parts = text.split()
    if parts and parts[0] == "xbox":
        return XboxMode()
    if parts and parts[0] == "uart":
        baud = int(parts[1]) if len(parts) > 1 else 115200
        if not 300 <= baud <= 3000000:
            raise ValueError("velocidad")
        return UartMode(baud, False)
    if parts and parts[0] == "ps5":
        return UartMode(115200, True)
    raise ValueError("modo desconocido")


def load_cfg():
    try:
        with open(CFG) as f:
            return f.read().strip()
    except OSError:
        return "ps5"


def save_cfg(text):
    if load_cfg() != text:
        with open(CFG, "w") as f:
            f.write(text)


class App:
    def __init__(self):
        self.mode = None
        self.name = ""
        self.set_mode(load_cfg())

    def set_mode(self, text):
        if self.mode:
            self.mode.close()
            self.mode = None
        try:
            self.mode = make_mode(text)
            self.name = text
            save_cfg(text)
            out("#modo " + text)
        except Exception as e:
            out("#error %s" % e)

    def command(self, line):
        if line == "!id":
            out("#id lector-consolas %s modo=%s" % (VERSION, self.name))
        elif line.startswith("!mode "):
            self.set_mode(line[6:].strip())
        elif line == "!force":
            if self.mode:
                self.mode.force()
        elif line == "!test":
            if self.mode:
                self.mode.close()
                self.mode = None
            out("#prueba " + self_test())
            self.set_mode(self.name or load_cfg())
        elif line == "!bootsel":
            import machine
            machine.bootloader()
        elif line.startswith("!"):
            out("#error comando desconocido")
        elif line and self.mode:
            self.mode.send(line)

    def run(self):
        poller = select.poll()
        poller.register(sys.stdin, select.POLLIN)
        line = ""
        try:
            while True:
                while poller.poll(0):
                    c = sys.stdin.read(1)
                    if c == "\n" or c == "\r":
                        self.command(line.strip())
                        line = ""
                    elif len(line) < 256:
                        line += c
                if self.mode:
                    self.mode.poll()
                time.sleep_ms(1)
        finally:
            if self.mode:
                self.mode.close()


if __name__ == "__main__":
    App().run()
