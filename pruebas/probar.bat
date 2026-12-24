@echo off
rem Uso: probar.bat CARPETA_PARA_CAPTURAS
setlocal
cd /d "%~dp0.."
set NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%NET%\csc.exe" /nologo /codepage:65001 /target:exe /define:PRUEBAS /out:"%~1\pruebas.exe" /lib:"%NET%\WPF" /resource:firmware\main.py,main.py /resource:app\Ventana.xaml,Ventana.xaml /resource:app\puntos_xbox.jpg,puntos_xbox.jpg /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Management.dll /r:System.Xml.dll /r:System.Xml.Linq.dll app\Nucleo.cs app\Idioma.cs app\Puntos.cs app\Visor.cs app\Ventana.cs pruebas\Pruebas.cs || exit /b 1
"%~1\pruebas.exe" "%~1"
