# Lector de consolas con Raspberry Pi Pico

[English](README.en.md)

App de Windows que flashea una Raspberry Pi Pico y lee el diagnóstico de la consola que elijas:

- **PS5:** historial de errores, por UART.
- **Xbox Series X y Series S:** códigos de arranque (POST), por I2C.
- **Otros equipos:** UART de 3.3 V a la velocidad que quieras.

La app está en español e inglés. Te pregunta el idioma la primera vez y puedes cambiarlo con **Idioma / Language**.

![Ventana de la app con datos de ejemplo](docs/captura.png)

> [!WARNING]
> **Beta: todavía no se ha probado con una consola real.** En una Raspberry Pi Pico real funcionan el flasheo, el cambio de modo, la autoprueba y el envío y recepción por UART; la lectura de códigos de una consola solo ha pasado pruebas simuladas.
> Un error de conexión puede dañar la consola o la Pico. Úsalo bajo tu propio riesgo, mide antes de conectar y no lo uses si no tienes experiencia soldando en placas.

## Qué necesitas

- Windows 10 u 11 de 64 bits. No hay que instalar nada más.
- Raspberry Pi Pico, Pico W, Pico 2 o Pico 2 W, y un cable USB de datos.
- Tres cables, soldador y multímetro.

## Conexiones

Todos los modos usan los mismos tres pines de la Pico. Elige el modo **antes** de conectar los cables a la consola.

| Pico | PS5 y otros equipos | Xbox (conector AARDVARK) |
|---|---|---|
| GP0 (pin 1) | RX | SDA, pin 3 |
| GP1 (pin 2) | TX | SCL, pin 1 |
| GND (pin 3) | GND | GND, pin 2 |

- Conecta solo señales y GND. **Nunca** unas 3V3, VSYS ni VBUS de la Pico con la consola.
- Solo señales de 3.3 V. Mide antes de conectar.
- Los puntos cambian según la placa (EDM-0xx en PS5). Pulsa **Ver los puntos** para ver la foto de tu modelo. Acércala con la rueda del ratón y arrástrala para moverla.
- EDM-051/052: las guías no coinciden en cuál es TX y cuál RX. Si no responde, intercambia esos dos cables.
- No hay foto de la PS5 Pro porque no encontré una fuente confiable.

## Uso

1. Descarga el zip de la [versión más reciente](https://github.com/NosabeYT1/PicoConsolas/releases), extráelo, abre `PicoConsolas.exe` y elige la consola.
2. Mantén presionado BOOTSEL, conecta la Pico por USB y suelta. Pulsa **Flashear Pico**.
   La app descarga MicroPython 1.29.0 de micropython.org y comprueba su huella SHA-256.
3. Pulsa **Descargar códigos** una vez, para ver las descripciones.
4. Lee la consola:
   - **PS5:** déjala en reposo, con la fuente conectada, y pulsa **Leer errores**.
   - **Xbox:** enciéndela. Los códigos aparecen solos.

Para cambiar de consola basta con elegir otra opción; no hay que volver a flashear.

### Probar la Pico y los cables

Con la Pico conectada y **sin la consola**, une entre sí las puntas de los cables de GP0 y GP1 y pulsa **Probar Pico y cables**. La app dice si todo funciona o qué revisar: cable suelto, contacto con GND, voltaje en los pines o un pin dañado.

Si llega voltaje a los pines, la Pico no envía nada. La prueba no revisa el cable de GND ni las soldaduras de la consola.

Si flasheaste la Pico con la versión 1.4, pulsa antes **Actualizar la Pico**.

El `.exe` no está firmado, así que Windows puede mostrar una advertencia al abrirlo. También puedes compilarlo tú.

## Compilar

Ejecuta `compilar.bat`. Usa el compilador que ya trae Windows y crea `PicoConsolas.exe`.

| Carpeta | Contenido |
|---|---|
| `app/` | Ventana, textos en inglés (`Idioma.cs`) y puntos de cada placa (`Puntos.cs`) |
| `firmware/` | Programa de la Pico, en MicroPython |
| `pruebas/` | `probar.bat CARPETA` prueba la app y guarda capturas (necesita internet); `prueba_firmware.py` prueba el firmware con Python |

## Cómo ayudar

Lo más útil es probarlo con hardware real. Abre un issue con el modelo de la consola, el de la placa, la Pico que usaste y el reporte que guarda la app. También sirven fotos propias y nítidas de los puntos de EDM-030, EDM-051/052 y PS5 Pro.

## Créditos y licencia

El código usa la licencia [MIT](LICENSE). Lo de otras personas está en [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md):

- La lectura de Xbox se basa en [PicoDurangoPOST](https://github.com/xboxoneresearch/PicoDurangoPOST), del Xbox One Research Project. Su esquema, de ACE Console Repairs, va incluido.
- Fotos: [iFixit](https://www.ifixit.com) (CC BY-NC-SA 3.0), [ConsoleServiceTool](https://consoleservicetool.com) y [Console Therapy](https://consoletherapy.co.uk). La app las carga de su sitio y las guarda en `datos/`.
- Descripciones de códigos: [uartcodes.com](https://uartcodes.com) y [errors.xboxresearch.com](https://errors.xboxresearch.com). Son aportes de la comunidad, no datos oficiales.

Proyecto no oficial, sin relación con Sony, Microsoft ni Raspberry Pi.
