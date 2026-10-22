using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Ascon.Pilot.Bim.SDK;
using Ascon.Pilot.Bim.SDK.ModelStorage;
using Ascon.Pilot.Bim.SDK.ModelViewer;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    /// <summary>
    /// Формирует штатные пространственные данные Pilot-BIM для импортированного BCF-замечания.
    ///
    /// Поведение стабильной версии 1.2.4.1 сохранено как резервное. Начиная с 1.2.5
    /// дополнительно воспроизводится штатный принцип точки замечания Pilot:
    /// placement = точкаНаПоверхностиВКоординатахЧастиМодели - центрОсновнойСетки.
    /// Точка на поверхности определяется пересечением луча камеры с основной сеткой.
    /// Если пересечение вычислить нельзя, используется ближайшая вершина сетки.
    /// </summary>
    internal sealed class PilotImportSceneDataService
    {
        private readonly IModelViewer _viewer;
        private readonly IModelStorage _storage;
        private readonly DateTime _modelVersion;

        public PilotImportSceneDataService(IModelViewer viewer, IModelStorage storage, DateTime modelVersion)
        {
            _viewer = viewer;
            _storage = storage;
            _modelVersion = modelVersion;
        }

        public async Task<IList<string>> PrepareAsync(IEnumerable<BcfImportTopic> topics)
        {
            var warnings = new List<string>();
            var selected = topics.Where(x => x != null && x.ObjectMatched &&
                                             x.PilotElementId != Guid.Empty &&
                                             x.ModelPartId != Guid.Empty)
                                 .ToList();
            if (selected.Count == 0)
                return warnings;

            var originalSelection = _viewer.GetSelection().ToList();
            var originalCamera = _viewer.GetCameraPosition();
            var displaySettings = _viewer.GetDisplaySettings();
            bool? originalAnimation = null;

            try
            {
                if (displaySettings != null && displaySettings.ModelViewerCommonSettings != null)
                {
                    originalAnimation = displaySettings.ModelViewerCommonSettings.UseCameraAnimation;
                    if (originalAnimation.Value)
                    {
                        displaySettings.ModelViewerCommonSettings.UseCameraAnimation = false;
                        _viewer.SetDisplaySettings(displaySettings);
                    }
                }

                foreach (var topic in selected)
                {
                    try
                    {
                        var id = new ModelElementId(topic.PilotElementId, topic.ModelPartId);

                        // Сохраняем уже проверенный центр из 1.2.4.1 как безопасный резервный вариант.
                        Point3 stableCenter;
                        if (!TryGetElementCenter(id, out stableCenter))
                        {
                            warnings.Add("«" + topic.Title + "»: не удалось вычислить геометрию BIM-элемента; " +
                                         "привязка к объекту будет отключена для защиты Pilot-BIM.");
                            topic.PilotPlacementXml = null;
                            continue;
                        }

                        // Если у части модели отсутствует матрица, проверяем, совпадают ли
                        // локальные координаты сетки с координатами сцены Pilot. Для этого
                        // временно кадрируем выбранный элемент и сравниваем его центр с
                        // опорной точкой камеры Pilot. Саму камеру BCF не заменяем FitToView.
                        ICameraPosition identityProbeCamera = null;
                        if (topic.SourceCamera != null &&
                            string.IsNullOrWhiteSpace(topic.PilotModelPartTransformation))
                        {
                            _viewer.ClearSelection();
                            _viewer.Select(new[] { (IModelElementId)id });
                            _viewer.FitToView(new[] { (IModelElementId)id });
                            await Task.Delay(150);
                            identityProbeCamera = _viewer.GetCameraPosition();
                        }

                        string bcfCameraDiagnostic;
                        var bcfCameraApplied = TryPrepareFromBcfCamera(
                            topic,
                            id,
                            identityProbeCamera,
                            out bcfCameraDiagnostic);

                        if (bcfCameraApplied &&
                            !string.IsNullOrWhiteSpace(bcfCameraDiagnostic))
                        {
                            // Информация полезна при приёмке новой IFC-модели: важно знать,
                            // что штатная BCF-камера восстановлена без матрицы размещения.
                            warnings.Add("«" + topic.Title + "»: " + bcfCameraDiagnostic);
                        }

                        if (bcfCameraApplied)
                        {
                            // Используем snapshot из BCF вместе с исходной камерой Renga.
                            // Это сохраняет согласованность миниатюры и точки взгляда.
                            if (topic.Snapshot != null && topic.Snapshot.Length > 0)
                                topic.PilotImageXml = SerializeBase64(topic.Snapshot);

                            // Если BCF не содержит snapshot, создаём только резервную миниатюру.
                            // Камеру и placement при этом не заменяем результатом FitToView.
                            if (string.IsNullOrWhiteSpace(topic.PilotImageXml))
                            {
                                _viewer.ClearSelection();
                                _viewer.Select(new[] { (IModelElementId)id });
                                _viewer.FitToView(new[] { (IModelElementId)id });
                                await Task.Delay(150);

                                var fallbackScreenshot = _viewer.MakeScreenshot(960, 540);
                                if (fallbackScreenshot != null && fallbackScreenshot.Length > 0)
                                    topic.PilotImageXml = SerializeBase64(fallbackScreenshot);
                            }
                        }
                        else
                        {
                            // Резервный механизм сохранён: если в BCF нет пригодной PerspectiveCamera
                            // или не удалось преобразовать её в систему координат Pilot, используем
                            // проверенный FitToView из версии 1.2.5.
                            _viewer.ClearSelection();
                            _viewer.Select(new[] { (IModelElementId)id });
                            _viewer.FitToView(new[] { (IModelElementId)id });

                            await Task.Delay(150);

                            var camera = _viewer.GetCameraPosition();

                            Point3 nativeOffset;
                            string placementDiagnostic = camera == null ? "Pilot не вернул камеру после FitToView" : null;
                            if (camera != null && TryGetNativeTouchPointOffset(
                                    id,
                                    topic.PilotModelPartTransformation,
                                    camera,
                                    out nativeOffset,
                                    out placementDiagnostic))
                            {
                                topic.PilotPlacementXml = SerializePoint(nativeOffset.X, nativeOffset.Y, nativeOffset.Z);
                            }
                            else
                            {
                                topic.PilotPlacementXml = SerializePoint(stableCenter.X, stableCenter.Y, stableCenter.Z);
                                if (!string.IsNullOrWhiteSpace(placementDiagnostic))
                                    warnings.Add("«" + topic.Title + "»: жёлтый маркер рассчитан в режиме совместимости 1.2.5: " + placementDiagnostic);
                            }

                            if (camera != null)
                                topic.PilotCameraPositionXml = SerializeCamera(camera);

                            var screenshot = _viewer.MakeScreenshot(960, 540);
                            if (screenshot != null && screenshot.Length > 0)
                                topic.PilotImageXml = SerializeBase64(screenshot);

                            if (!string.IsNullOrWhiteSpace(bcfCameraDiagnostic))
                                warnings.Add("«" + topic.Title + "»: камера BCF не применена, использован FitToView: " + bcfCameraDiagnostic);
                        }

                        if (string.IsNullOrWhiteSpace(topic.PilotCameraPositionXml))
                            warnings.Add("«" + topic.Title + "»: не удалось сформировать положение камеры для точки взгляда.");
                        if (string.IsNullOrWhiteSpace(topic.PilotImageXml))
                            warnings.Add("«" + topic.Title + "»: не удалось сформировать изображение для точки взгляда.");
                    }
                    catch (Exception ex)
                    {
                        topic.PilotPlacementXml = null;
                        topic.PilotCameraPositionXml = null;
                        topic.PilotImageXml = null;
                        warnings.Add("«" + topic.Title + "»: не удалось подготовить native viewpoint Pilot: " + ex.Message);
                    }
                }
            }
            finally
            {
                try
                {
                    if (originalAnimation.HasValue && displaySettings != null &&
                        displaySettings.ModelViewerCommonSettings != null)
                    {
                        displaySettings.ModelViewerCommonSettings.UseCameraAnimation = originalAnimation.Value;
                        _viewer.SetDisplaySettings(displaySettings);
                    }
                }
                catch { }

                try
                {
                    if (originalCamera != null)
                        _viewer.SetCameraPosition(originalCamera);
                }
                catch { }

                try
                {
                    _viewer.ClearSelection();
                    if (originalSelection.Count > 0)
                        _viewer.Select(originalSelection);
                }
                catch { }

                await Task.Delay(100);
            }

            return warnings;
        }

        /// <summary>
        /// Диагностика штатного замечания на той же крыше подтвердила зависимость:
        /// modelPartLocal(Camera.View) = primaryMeshCenter + remark.placement.
        /// Метод воспроизводит этот принцип и выбирает реальную точку на поверхности.
        /// </summary>
        private bool TryPrepareFromBcfCamera(
            BcfImportTopic topic,
            IModelElementId id,
            ICameraPosition identityProbeCamera,
            out string diagnostic)
        {
            diagnostic = null;

            if (topic.SourceCamera == null)
            {
                diagnostic = "в BCF отсутствует PerspectiveCamera";
                return false;
            }

            PrimaryMesh mesh;
            if (!TryLoadPrimaryMesh(id, out mesh))
            {
                diagnostic = "не найден основной mesh BIM-элемента";
                return false;
            }

            SceneTransformation transformation;
            if (!SceneTransformation.TryParse(
                    topic.PilotModelPartTransformation,
                    out transformation))
            {
                if (!string.IsNullOrWhiteSpace(topic.PilotModelPartTransformation))
                {
                    diagnostic = "bim_transformation задан, но не распознан (" +
                        (topic.PilotModelPartTransformationDiagnostic ?? "диагностика недоступна") + ")";
                    return false;
                }

                string identityDiagnostic;
                if (!TryVerifyIdentityCoordinateSystem(mesh, identityProbeCamera, out identityDiagnostic))
                {
                    diagnostic = "bim_transformation отсутствует или пуст (" +
                        (topic.PilotModelPartTransformationDiagnostic ?? "данные отсутствуют") +
                        "); единичная матрица не подтверждена: " + identityDiagnostic;
                    return false;
                }

                // Отсутствующая матрица не означает автоматически, что она единичная.
                // Принимаем её лишь после проверки совпадения центров в Pilot и BIM.
                transformation = SceneTransformation.CreateVerifiedIdentity();
                diagnostic = "bim_transformation отсутствует; подтверждена единая система " +
                    "координат BIM-элемента и сцены Pilot (" + identityDiagnostic +
                    "). Применена исходная BCF PerspectiveCamera.";
            }

            var metresPerLocalUnit = transformation.LocalUnitToMetres;
            if (metresPerLocalUnit <= 0.000000001)
            {
                diagnostic = "некорректный масштаб части модели";
                return false;
            }

            // BCF хранит координаты камеры в метрах исходной модели.
            // Сначала переводим их обратно в локальные единицы части модели,
            // затем применяем bim_transformation и получаем координаты сцены Pilot.
            var localCamera = new Point3(
                topic.SourceCamera.ViewPointX / metresPerLocalUnit,
                topic.SourceCamera.ViewPointY / metresPerLocalUnit,
                topic.SourceCamera.ViewPointZ / metresPerLocalUnit);

            var localDirection = Normalize(new Point3(
                topic.SourceCamera.DirectionX,
                topic.SourceCamera.DirectionY,
                topic.SourceCamera.DirectionZ));

            var localUp = Normalize(new Point3(
                topic.SourceCamera.UpX,
                topic.SourceCamera.UpY,
                topic.SourceCamera.UpZ));

            if (LengthSquared(localDirection) < 0.5 ||
                LengthSquared(localUp) < 0.5)
            {
                diagnostic = "BCF содержит некорректный вектор направления или UpVector";
                return false;
            }

            // Для штатного маркера замечания ищем реальную точку поверхности
            // на луче исходной камеры BCF независимо от программы-источника. Если точного пересечения нет,
            // выбираем ближайшую вершину около проекции центра объекта на луч.
            Point3 surfacePoint;
            Point3 targetPoint;

            if (TryRaycast(
                    mesh.Vertices,
                    localCamera,
                    localDirection,
                    out surfacePoint))
            {
                targetPoint = surfacePoint;
            }
            else
            {
                var toCenter = mesh.Center - localCamera;
                var projection = Dot(toCenter, localDirection);

                targetPoint = projection > 0.0
                    ? localCamera + localDirection * projection
                    : mesh.Center;

                surfacePoint = FindClosestVertex(
                    mesh.Vertices,
                    targetPoint);
            }

            var placement = surfacePoint - mesh.Center;
            if (!IsFinite(placement))
            {
                diagnostic = "не удалось определить корректный placement маркера";
                return false;
            }

            topic.PilotPlacementXml = SerializePoint(
                placement.X,
                placement.Y,
                placement.Z);

            double sceneX;
            double sceneY;
            double sceneZ;

            transformation.LocalPointToScene(
                localCamera.X,
                localCamera.Y,
                localCamera.Z,
                out sceneX,
                out sceneY,
                out sceneZ);

            double sceneDirectionX;
            double sceneDirectionY;
            double sceneDirectionZ;

            transformation.LocalVectorToScene(
                localDirection.X,
                localDirection.Y,
                localDirection.Z,
                out sceneDirectionX,
                out sceneDirectionY,
                out sceneDirectionZ);

            var sceneDirection = Normalize(new Point3(
                sceneDirectionX,
                sceneDirectionY,
                sceneDirectionZ));

            double sceneUpX;
            double sceneUpY;
            double sceneUpZ;

            transformation.LocalVectorToScene(
                localUp.X,
                localUp.Y,
                localUp.Z,
                out sceneUpX,
                out sceneUpY,
                out sceneUpZ);

            var sceneUp = MakePerpendicularUp(
                sceneDirection,
                new Point3(sceneUpX, sceneUpY, sceneUpZ));

            if (LengthSquared(sceneDirection) < 0.5 ||
                LengthSquared(sceneUp) < 0.5)
            {
                diagnostic = "не удалось преобразовать направление камеры в сцену Pilot";
                return false;
            }

            double viewX;
            double viewY;
            double viewZ;

            transformation.LocalPointToScene(
                targetPoint.X,
                targetPoint.Y,
                targetPoint.Z,
                out viewX,
                out viewY,
                out viewZ);

            var fieldOfView = topic.SourceCamera.FieldOfViewDegrees;
            if (fieldOfView < 1.0 || fieldOfView > 179.0)
                fieldOfView = 45.0;

            var angleRadians = fieldOfView * Math.PI / 180.0;

            topic.PilotCameraPositionXml = SerializeCamera(
                sceneX,
                sceneY,
                sceneZ,
                sceneDirection.X,
                sceneDirection.Y,
                sceneDirection.Z,
                sceneUp.X,
                sceneUp.Y,
                sceneUp.Z,
                angleRadians,
                viewX,
                viewY,
                viewZ);

            if (string.IsNullOrWhiteSpace(topic.PilotCameraPositionXml) ||
                string.IsNullOrWhiteSpace(topic.PilotPlacementXml))
            {
                diagnostic = "не удалось сформировать cameraPosition или placement";
                return false;
            }

            return true;
        }

        private static bool TryVerifyIdentityCoordinateSystem(
            PrimaryMesh mesh,
            ICameraPosition fittedCamera,
            out string diagnostic)
        {
            diagnostic = null;
            if (fittedCamera == null || mesh.Vertices == null || mesh.Vertices.Count < 3)
            {
                diagnostic = "нет камеры FitToView или валидной сетки для проверки";
                return false;
            }

            // Опорная точка камеры после FitToView задана в координатах сцены Pilot.
            // Центр первичной сетки получен в локальных координатах части модели.
            // При отсутствии смещения эти точки должны практически совпадать.
            var scenePivot = new Point3(
                fittedCamera.PivotX,
                fittedCamera.PivotY,
                fittedCamera.PivotZ);
            if (!IsFinite(scenePivot) || !IsFinite(mesh.Center))
            {
                diagnostic = "координаты центра не являются конечными числами";
                return false;
            }

            var minX = double.MaxValue;
            var minY = double.MaxValue;
            var minZ = double.MaxValue;
            var maxX = double.MinValue;
            var maxY = double.MinValue;
            var maxZ = double.MinValue;
            foreach (var point in mesh.Vertices)
            {
                minX = Math.Min(minX, point.X);
                minY = Math.Min(minY, point.Y);
                minZ = Math.Min(minZ, point.Z);
                maxX = Math.Max(maxX, point.X);
                maxY = Math.Max(maxY, point.Y);
                maxZ = Math.Max(maxZ, point.Z);
            }

            var extentX = maxX - minX;
            var extentY = maxY - minY;
            var extentZ = maxZ - minZ;
            var diagonal = Math.Sqrt(extentX * extentX +
                                     extentY * extentY + extentZ * extentZ);
            if (double.IsNaN(diagonal) || double.IsInfinity(diagonal) || diagonal < 1.0)
            {
                diagnostic = "габарит сетки отсутствует или не соответствует миллиметрам Pilot";
                return false;
            }

            var delta = scenePivot - mesh.Center;
            var error = Math.Sqrt(LengthSquared(delta));
            // Допуск учитывает особенности кадрирования несимметричных сеток.
            // При этом смещения части модели в тысячи миллиметров будут отклонены.
            var tolerance = Math.Max(75.0, diagonal * 0.15);
            diagnostic = "расстояние между центрами " +
                error.ToString("0.##", CultureInfo.InvariantCulture) +
                " мм, допустимо " +
                tolerance.ToString("0.##", CultureInfo.InvariantCulture) + " мм";
            return !double.IsNaN(error) && !double.IsInfinity(error) &&
                   error <= tolerance;
        }

        private bool TryGetNativeTouchPointOffset(
            IModelElementId id,
            string modelPartTransformation,
            ICameraPosition camera,
            out Point3 offset,
            out string diagnostic)
        {
            offset = new Point3();
            diagnostic = null;

            PrimaryMesh mesh;
            if (!TryLoadPrimaryMesh(id, out mesh))
            {
                diagnostic = "не найден основной mesh элемента";
                return false;
            }

            SceneTransformation transformation;
            if (!SceneTransformation.TryParse(modelPartTransformation, out transformation))
            {
                diagnostic = "не удалось разобрать bim_transformation части модели";
                return false;
            }

            double cameraX, cameraY, cameraZ;
            double pivotX, pivotY, pivotZ;
            transformation.ScenePointToLocal(camera.X, camera.Y, camera.Z, out cameraX, out cameraY, out cameraZ);
            transformation.ScenePointToLocal(camera.PivotX, camera.PivotY, camera.PivotZ, out pivotX, out pivotY, out pivotZ);

            var rayOrigin = new Point3(cameraX, cameraY, cameraZ);
            var rayTarget = new Point3(pivotX, pivotY, pivotZ);
            var rayDirection = rayTarget - rayOrigin;

            Point3 surfacePoint;
            if (!TryRaycast(mesh.Vertices, rayOrigin, rayDirection, out surfacePoint))
            {
                // В необычной модели сетка может быть нетреугольной или вырожденной.
                // Реальная вершина всё равно предпочтительнее центра объёма из 1.2.4.1,
                // потому что находится на отображаемой поверхности и позволяет показать маркер Pilot.
                surfacePoint = FindClosestVertex(mesh.Vertices, rayTarget);
            }

            offset = surfacePoint - mesh.Center;
            return IsFinite(offset);
        }

        /// <summary>
        /// Собирает треугольники ВСЕХ геометрических экземпляров BIM-элемента.
        /// Центр для штатного placement Pilot по-прежнему берётся от первой
        /// валидной сетки — это подтверждено испытаниями штатных замечаний.
        /// Остальные сетки используются только для поиска поверхности маркера.
        /// </summary>
        private bool TryLoadPrimaryMesh(IModelElementId id, out PrimaryMesh primary)
        {
            primary = new PrimaryMesh();
            var instances = _storage.LoadElementMeshInstances(id, _modelVersion).ToList();
            if (instances.Count == 0)
                return false;

            var allVertices = new List<Point3>();
            var hasPrimary = false;
            var primaryCenter = new Point3();

            foreach (var instance in instances)
            {
                var definition = _storage.LoadMeshDefinition(instance.MeshDefinitionId);
                if (definition == null)
                    continue;

                var source = definition.Vertices.ToArray();
                if (source.Length < 9)
                    continue;

                var matrix = ToNumericsMatrix(instance.Placement);
                var instanceVertices = new List<Point3>();
                var minX = double.MaxValue;
                var minY = double.MaxValue;
                var minZ = double.MaxValue;
                var maxX = double.MinValue;
                var maxY = double.MinValue;
                var maxZ = double.MinValue;

                // Пропускаем только целиком некорректные треугольники,
                // чтобы сохранять порядок вершин по три и не получать
                // искусственные треугольники между соседними сетками.
                for (var i = 0; i + 8 < source.Length; i += 9)
                {
                    var triangle = new Point3[3];
                    var valid = true;
                    for (var v = 0; v < 3; v++)
                    {
                        var index = i + v * 3;
                        var transformed = Vector3.Transform(
                            new Vector3(source[index], source[index + 1], source[index + 2]), matrix);
                        var point = new Point3(transformed.X, transformed.Y, transformed.Z);
                        if (!IsFinite(point))
                        {
                            valid = false;
                            break;
                        }
                        triangle[v] = point;
                    }

                    if (!valid)
                        continue;

                    foreach (var point in triangle)
                    {
                        instanceVertices.Add(point);
                        minX = Math.Min(minX, point.X); maxX = Math.Max(maxX, point.X);
                        minY = Math.Min(minY, point.Y); maxY = Math.Max(maxY, point.Y);
                        minZ = Math.Min(minZ, point.Z); maxZ = Math.Max(maxZ, point.Z);
                    }
                }

                if (instanceVertices.Count < 3)
                    continue;

                if (!hasPrimary)
                {
                    primaryCenter = new Point3(
                        (minX + maxX) / 2.0,
                        (minY + maxY) / 2.0,
                        (minZ + maxZ) / 2.0);
                    hasPrimary = true;
                }

                allVertices.AddRange(instanceVertices);
            }

            if (!hasPrimary)
                return false;

            primary = new PrimaryMesh
            {
                Vertices = allVertices,
                Center = primaryCenter
            };
            return true;
        }

        private bool TryGetElementCenter(IModelElementId id, out Point3 center)
        {
            center = new Point3();
            var instances = _storage.LoadElementMeshInstances(id, _modelVersion).ToList();
            if (instances.Count == 0)
                return false;

            var hasPoint = false;
            var minX = double.MaxValue;
            var minY = double.MaxValue;
            var minZ = double.MaxValue;
            var maxX = double.MinValue;
            var maxY = double.MinValue;
            var maxZ = double.MinValue;

            foreach (var instance in instances)
            {
                var definition = _storage.LoadMeshDefinition(instance.MeshDefinitionId);
                if (definition == null)
                    continue;

                var vertices = definition.Vertices.ToArray();
                var placement = ToNumericsMatrix(instance.Placement);
                for (var i = 0; i + 2 < vertices.Length; i += 3)
                {
                    var p = Vector3.Transform(new Vector3(vertices[i], vertices[i + 1], vertices[i + 2]), placement);
                    if (float.IsNaN(p.X) || float.IsNaN(p.Y) || float.IsNaN(p.Z) ||
                        float.IsInfinity(p.X) || float.IsInfinity(p.Y) || float.IsInfinity(p.Z))
                        continue;

                    hasPoint = true;
                    minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                    minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
                    minZ = Math.Min(minZ, p.Z); maxZ = Math.Max(maxZ, p.Z);
                }
            }

            if (!hasPoint)
                return false;

            center = new Point3(
                (minX + maxX) / 2.0,
                (minY + maxY) / 2.0,
                (minZ + maxZ) / 2.0);
            return true;
        }

        private static bool TryRaycast(IList<Point3> vertices, Point3 origin, Point3 direction, out Point3 hit)
        {
            hit = new Point3();
            if (vertices == null || vertices.Count < 3 || LengthSquared(direction) < 0.000000000001)
                return false;

            var bestT = double.MaxValue;
            var found = false;

            // В проверенном IFC сетка Pilot представлена последовательным списком треугольников.
            for (var i = 0; i + 2 < vertices.Count; i += 3)
            {
                double t;
                if (!RayTriangle(origin, direction, vertices[i], vertices[i + 1], vertices[i + 2], out t))
                    continue;

                if (t >= 0.0 && t < bestT)
                {
                    bestT = t;
                    found = true;
                }
            }

            if (!found)
                return false;

            hit = origin + direction * bestT;
            return IsFinite(hit);
        }

        private static bool RayTriangle(Point3 origin, Point3 direction, Point3 a, Point3 b, Point3 c, out double t)
        {
            t = 0.0;
            const double epsilon = 0.000000001;

            var edge1 = b - a;
            var edge2 = c - a;
            var p = Cross(direction, edge2);
            var determinant = Dot(edge1, p);
            if (Math.Abs(determinant) < epsilon)
                return false;

            var inv = 1.0 / determinant;
            var s = origin - a;
            var u = Dot(s, p) * inv;
            if (u < 0.0 || u > 1.0)
                return false;

            var q = Cross(s, edge1);
            var v = Dot(direction, q) * inv;
            if (v < 0.0 || u + v > 1.0)
                return false;

            t = Dot(edge2, q) * inv;
            return t >= 0.0;
        }

        private static Point3 FindClosestVertex(IList<Point3> vertices, Point3 target)
        {
            var best = vertices[0];
            var bestDistance = LengthSquared(best - target);
            for (var i = 1; i < vertices.Count; i++)
            {
                var distance = LengthSquared(vertices[i] - target);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = vertices[i];
                }
            }
            return best;
        }

        private static Point3 Normalize(Point3 value)
        {
            var length = Math.Sqrt(LengthSquared(value));
            if (length < 0.000000001)
                return new Point3();
            return value * (1.0 / length);
        }

        private static Point3 MakePerpendicularUp(Point3 direction, Point3 preferredUp)
        {
            var up = Normalize(preferredUp);
            if (LengthSquared(up) < 0.5 || Math.Abs(Dot(direction, up)) > 0.999)
                up = Math.Abs(direction.Z) > 0.95
                    ? new Point3(0, 1, 0)
                    : new Point3(0, 0, 1);

            var right = Normalize(Cross(direction, up));
            if (LengthSquared(right) < 0.5)
                right = Normalize(Cross(direction, new Point3(0, 1, 0)));

            return Normalize(Cross(right, direction));
        }

        private static double Dot(Point3 a, Point3 b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        private static Point3 Cross(Point3 a, Point3 b)
        {
            return new Point3(
                a.Y * b.Z - a.Z * b.Y,
                a.Z * b.X - a.X * b.Z,
                a.X * b.Y - a.Y * b.X);
        }

        private static double LengthSquared(Point3 value)
        {
            return Dot(value, value);
        }

        private static bool IsFinite(Point3 value)
        {
            return !double.IsNaN(value.X) && !double.IsNaN(value.Y) && !double.IsNaN(value.Z) &&
                   !double.IsInfinity(value.X) && !double.IsInfinity(value.Y) && !double.IsInfinity(value.Z);
        }

        private static System.Numerics.Matrix4x4 ToNumericsMatrix(Ascon.Pilot.Bim.SDK.Matrix4x4 m)
        {
            return new System.Numerics.Matrix4x4(
                (float)m.M11, (float)m.M12, (float)m.M13, (float)m.M14,
                (float)m.M21, (float)m.M22, (float)m.M23, (float)m.M24,
                (float)m.M31, (float)m.M32, (float)m.M33, (float)m.M34,
                (float)m.M41, (float)m.M42, (float)m.M43, (float)m.M44);
        }

        private static string SerializePoint(double x, double y, double z)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-16\"?>\r\n" +
                   "<Point3dfm xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">\r\n" +
                   "  <x>" + F(x) + "</x>\r\n" +
                   "  <y>" + F(y) + "</y>\r\n" +
                   "  <z>" + F(z) + "</z>\r\n" +
                   "</Point3dfm>";
        }

        private static string SerializeCamera(
            double x, double y, double z,
            double eyeX, double eyeY, double eyeZ,
            double upX, double upY, double upZ,
            double angle,
            double viewX, double viewY, double viewZ)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-16\"?>\r\n" +
                   "<CameraPosition xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">\r\n" +
                   "  <X>" + F(x) + "</X>\r\n" +
                   "  <Y>" + F(y) + "</Y>\r\n" +
                   "  <Z>" + F(z) + "</Z>\r\n" +
                   "  <EyeX>" + F(eyeX) + "</EyeX>\r\n" +
                   "  <EyeY>" + F(eyeY) + "</EyeY>\r\n" +
                   "  <EyeZ>" + F(eyeZ) + "</EyeZ>\r\n" +
                   "  <UpX>" + F(upX) + "</UpX>\r\n" +
                   "  <UpY>" + F(upY) + "</UpY>\r\n" +
                   "  <UpZ>" + F(upZ) + "</UpZ>\r\n" +
                   "  <Angle>" + F(angle) + "</Angle>\r\n" +
                   "  <ViewX>" + F(viewX) + "</ViewX>\r\n" +
                   "  <ViewY>" + F(viewY) + "</ViewY>\r\n" +
                   "  <ViewZ>" + F(viewZ) + "</ViewZ>\r\n" +
                   "</CameraPosition>";
        }

        private static string SerializeCamera(ICameraPosition camera)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-16\"?>\r\n" +
                   "<CameraPosition xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">\r\n" +
                   "  <X>" + F(camera.X) + "</X>\r\n" +
                   "  <Y>" + F(camera.Y) + "</Y>\r\n" +
                   "  <Z>" + F(camera.Z) + "</Z>\r\n" +
                   "  <EyeX>" + F(camera.EyeX) + "</EyeX>\r\n" +
                   "  <EyeY>" + F(camera.EyeY) + "</EyeY>\r\n" +
                   "  <EyeZ>" + F(camera.EyeZ) + "</EyeZ>\r\n" +
                   "  <Angle>" + F(camera.Angle) + "</Angle>\r\n" +
                   "  <ViewX>" + F(camera.PivotX) + "</ViewX>\r\n" +
                   "  <ViewY>" + F(camera.PivotY) + "</ViewY>\r\n" +
                   "  <ViewZ>" + F(camera.PivotZ) + "</ViewZ>\r\n" +
                   "</CameraPosition>";
        }

        private static string SerializeBase64(byte[] bytes)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-16\"?>\r\n" +
                   "<base64Binary>" + Convert.ToBase64String(bytes) + "</base64Binary>";
        }

        public static string EmptyClipPlanesXml()
        {
            return "<?xml version=\"1.0\" encoding=\"utf-16\"?>\r\n" +
                   "<ArrayOfClipPlane xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" />";
        }

        private static string F(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private struct PrimaryMesh
        {
            public IList<Point3> Vertices;
            public Point3 Center;
        }

        private struct Point3
        {
            public Point3(double x, double y, double z)
            {
                X = x;
                Y = y;
                Z = z;
            }

            public double X;
            public double Y;
            public double Z;

            public static Point3 operator +(Point3 a, Point3 b)
            {
                return new Point3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
            }

            public static Point3 operator -(Point3 a, Point3 b)
            {
                return new Point3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
            }

            public static Point3 operator *(Point3 a, double factor)
            {
                return new Point3(a.X * factor, a.Y * factor, a.Z * factor);
            }
        }
    }
}
