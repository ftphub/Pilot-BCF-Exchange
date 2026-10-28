# Pilot BCF Exchange 1.2.6 TEST 3.1

## Исправление сборки

В TEST 3 из-за ошибки формирования исходного архива были добавлены вызовы:

- `ReadPerspectiveCamera(...)`;
- `TryPrepareFromBcfCamera(...)`;

но определения самих методов не попали в соответствующие классы.

TEST 3.1 исправляет только эту ошибку упаковки исходников.

### Добавлено

- `BcfImportReader.ReadPerspectiveCamera(...)`;
- `BcfImportReader.TryDouble(...)`;
- `PilotImportSceneDataService.TryPrepareFromBcfCamera(...)`.

Логика камеры, интерфейс, защита от дублей и удаление замечаний
остаются такими же, как в TEST 3.

Предупреждения CS0618 по ICameraPosition/GetCameraPosition/SetCameraPosition
пока являются ожидаемыми и не блокируют сборку.
