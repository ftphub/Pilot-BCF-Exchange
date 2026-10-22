# Для разработчиков

## Кодовая база

Основной проект: `PilotBcfExchange.sln` / `PilotBcfExchange.csproj`, **C# 7.3**, **WPF**, **.NET Framework 4.7.2**, **x64**.

| Каталог | Назначение |
| --- | --- |
| `Plugin/` | MEF-плагин `IDataPlugin`, кнопка BCF в панели BIM-модели |
| `UI/` | Импорт/экспорт, сравнение, разрешение конфликтов, единая тема |
| `Services/` | BCF ZIP/XML, Pilot API, IFC, камера, метаданные, синхронизация |
| `Models/` | Модели данных BCF/Pilot и состояния импорта |
| `Infrastructure/` | Вспомогательные средства доступа к данным и ресурсам |
| `Resources/` | Иконка BCF |
| `qa/` | Отдельные проверочные сценарии, в том числе roundtrip BCF |
| `References/` | **Локальные SDK DLL** (не коммитить) |

## Основные исходники

- `Plugin/PilotBcfExchangePlugin.cs` — подключение к сервисам SDK, модельным вкладкам и событиям.
- `Plugin/BcfToolbarController.cs` — добавление кнопки, активность после загрузки хранилища.
- `Services/BcfExportService.cs` — BCF 2.1 на основе замечаний.
- `Services/BcfImportReader.cs` — чтение тем, комментариев, IFC-ссылок, видимости, ракурса.
- `Services/PilotIssueImportService.cs` — создание замечаний, обновление комментариев и текста.
- `Services/BcfTopicChangeDetector.cs`, `BcfChangeSnapshot.cs` — сравнение состояний.
- `Services/BcfTextConflictResolution.cs` — стратегии разрешения конфликтов.
- `Services/BcfRoundtripMetadata.cs`, `MetadataWriter.cs` — сохранение истории Topic/Comment GUID.
- `UI/ThemeHelper.cs` — светлая и тёмная палитра FIX3 UI.

## Правила изменений

1. Сохраните рабочую копию `1.2.9.6-FIX3-UI` перед доработками.
2. Не меняйте смысл GUID Topic и Comment — они нужны для предотвращения дублей.
3. Не добавляйте новые сообщения, если нельзя надёжно записать их идентификаторы в metadata.
4. Не переписывайте статус, камеру, IFC-привязку и другие поля при синхронизации только текста.
5. Следите за WPF-палитрой и состояниями выключенных кнопок в двух темах.
6. При изменении SDK сначала проверяйте **API-совместимость**, а затем клиент Pilot 26.19 на копии базы.
7. Добавляйте сценарии проверки и обновляйте `CHANGELOG.md`.

## Локальные проверки

```powershell
.\build.ps1 -Configuration Release
.\Validate-Bcf.ps1 -Path 'C:\test\exchange.bcf'
py -3 .\qa\check_bcf_roundtrip.py 'C:\test\original.bcf' 'C:\test\roundtrip.bcf'
```

Python-проверка roundtrip предназначена для локальных BCF-файлов; тестовые реальные BCF-файлы **не включены в публичный репозиторий**. Наличие результата статической проверки не означает прохождение интеграционного теста в Pilot.

## Публикация

Не прикрепляйте `References/*.dll`, базы, конфигурации клиентов и рабочие архивы BCF без разрешения. Для Release публикуйте собранный **собственный** `PilotBcfExchange.ext2.dll` и документацию, при условии соблюдения правил распространения среды Pilot SDK. См. [RELEASE_CHECKLIST_RU.md](RELEASE_CHECKLIST_RU.md).
