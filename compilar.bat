@echo off
setlocal
cd /d "%~dp0"
set NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%NET%\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /out:PicoConsolas.exe /win32icon:app\icono.ico /lib:"%NET%\WPF" /resource:firmware\main.py,main.py /resource:app\Ventana.xaml,Ventana.xaml /resource:app\puntos_xbox.jpg,puntos_xbox.jpg /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Management.dll /r:System.Xml.dll /r:System.Xml.Linq.dll app\Nucleo.cs app\Idioma.cs app\Puntos.cs app\Visor.cs app\Ventana.cs
if errorlevel 1 (echo Fallo la compilacion & exit /b 1)
echo Listo: PicoConsolas.exe
