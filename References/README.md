# SDK АСКОН — локальные зависимости

SDK DLL **не входят** в исходники или архив распространения.

`PilotBcfExchange.csproj` при сборке в Visual Studio автоматически берёт совместимую пару из установленного клиента Pilot-BIM 26.19, каталог `C:\Program Files\ASCON\Pilot-BIM\extensions\bim`:

- `Ascon.Pilot.SDK.dll` (в проверенной установке 26.16.182.0)
- `Ascon.Pilot.Bim.SDK.dll` (26.19.0.21747)

`build-release.cmd` использует те же ссылки MSBuild и **не копирует SDK** в репозиторий. Для нестандартной установки задайте `PILOT_BIM_DIR` или MSBuild-свойство `PilotBimDir`.

Никогда не заменяйте системные DLL в каталоге установленного Pilot и не выкладывайте их в GitHub.
