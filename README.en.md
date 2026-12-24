# Console reader with a Raspberry Pi Pico

[Español](README.md)

Windows app that flashes a Raspberry Pi Pico and reads diagnostics from the console you choose:

- **PS5:** error history, over UART.
- **Xbox Series X and Series S:** boot (POST) codes, over I2C.
- **Other devices:** 3.3 V UART at any speed.

The app is available in Spanish and English. It asks for your language the first time, and you can change it with **Idioma / Language**.

![App window](docs/screenshot.png)

> [!WARNING]
> **Beta: not yet tested with a real console.** On a real Raspberry Pi Pico, flashing, switching modes, the self-test and sending and receiving over UART work; reading codes from a console has only passed simulated tests.
> A wiring mistake can damage the console or the Pico. Use it at your own risk, measure before connecting, and do not use it if you have no experience soldering on circuit boards.

## What you need

- 64-bit Windows 10 or 11. Nothing else to install.
- Raspberry Pi Pico, Pico W, Pico 2 or Pico 2 W, and a USB data cable.
- Three wires, a soldering iron and a multimeter.

## Wiring

Every mode uses the same three Pico pins. Choose the mode **before** connecting the wires to the console.

| Pico | PS5 and other devices | Xbox (AARDVARK connector) |
|---|---|---|
| GP0 (pin 1) | RX | SDA, pin 3 |
| GP1 (pin 2) | TX | SCL, pin 1 |
| GND (pin 3) | GND | GND, pin 2 |

- Connect signals and GND only. **Never** connect the Pico's 3V3, VSYS or VBUS to the console.
- 3.3 V signals only. Measure before connecting.
- The points depend on the board (EDM-0xx on PS5). Press **Show the points** to see the photo for your model. Zoom with the mouse wheel and drag to move it.
- EDM-051/052: guides disagree on which point is TX and which is RX. If there is no response, swap those two wires.
- There is no PS5 Pro photo because I did not find a reliable source.

## Usage

1. Download the zip from the [latest release](https://github.com/NosabeYT1/PicoConsolas/releases), extract it, open `PicoConsolas.exe` and choose the console.
2. Hold BOOTSEL, plug the Pico in over USB, then release. Press **Flash Pico**.
   The app downloads MicroPython 1.29.0 from micropython.org and checks its SHA-256 hash.
3. Press **Download codes** once to see the descriptions.
4. Read the console:
   - **PS5:** leave it in standby with the power supply plugged in, and press **Read errors**.
   - **Xbox:** turn it on. Codes appear on their own.

To switch consoles, just choose another option; there is no need to flash again.

### Testing the Pico and the wires

With the Pico connected and **without the console**, join the free ends of the GP0 and GP1 wires and press **Test Pico and wires**. The app says whether everything works or what to check: a loose wire, contact with GND, voltage on the pins or a damaged pin.

If voltage reaches the pins, the Pico sends nothing. The test does not check the GND wire or the solder joints on the console.

If you flashed the Pico with version 1.4, press **Update the Pico** first.

The `.exe` is not signed, so Windows may show a warning when you open it. You can also build it yourself.

## Building

Run `compilar.bat`. It uses the compiler that ships with Windows and creates `PicoConsolas.exe`.

| Folder | Contents |
|---|---|
| `app/` | Window, English texts (`Idioma.cs`) and the points for each board (`Puntos.cs`) |
| `firmware/` | Pico program, in MicroPython |
| `pruebas/` | `probar.bat FOLDER` tests the app and saves screenshots (needs internet); `prueba_firmware.py` tests the firmware with Python |

Code comments and names are in Spanish.

## How to help

Testing on real hardware helps the most. Open an issue with the console model, the board model, the Pico you used and the report saved by the app. Your own sharp photos of the points on EDM-030, EDM-051/052 and PS5 Pro boards are also welcome.

## Credits and license

The code is under the [MIT](LICENSE) license. Work by others is listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md):

- Xbox reading is based on [PicoDurangoPOST](https://github.com/xboxoneresearch/PicoDurangoPOST) by the Xbox One Research Project. Its diagram, by ACE Console Repairs, is included.
- Photos: [iFixit](https://www.ifixit.com) (CC BY-NC-SA 3.0), [ConsoleServiceTool](https://consoleservicetool.com) and [Console Therapy](https://consoletherapy.co.uk). The app loads them from their sites and stores them in `datos/`.
- Code descriptions: [uartcodes.com](https://uartcodes.com) and [errors.xboxresearch.com](https://errors.xboxresearch.com). They are community contributions, not official data.

Unofficial project, not affiliated with Sony, Microsoft or Raspberry Pi.
