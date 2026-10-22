using System;
using Ascon.Pilot.Bim.SDK;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal static class CameraMapper
    {
        // Координаты сцены Pilot-BIM хранятся в миллиметрах.
        private const double PilotUnitsPerMetre = 1000.0;

        public static BcfCamera FromPilot(ICameraPosition2 camera)
        {
            if (camera == null)
                return DefaultCamera();

            bool transformationApplied;
            return FromComponents(
                camera.X, camera.Y, camera.Z,
                camera.EyeX, camera.EyeY, camera.EyeZ,
                camera.PivotX, camera.PivotY, camera.PivotZ, true,
                0, 0, 0, false,
                camera.Angle,
                null,
                out transformationApplied);
        }

        public static BcfCamera FromComponents(
            double x, double y, double z,
            double eyeX, double eyeY, double eyeZ,
            double targetX, double targetY, double targetZ,
            double angle)
        {
            bool transformationApplied;
            return FromComponents(
                x, y, z,
                eyeX, eyeY, eyeZ,
                targetX, targetY, targetZ, true,
                0, 0, 0, false,
                angle,
                null,
                out transformationApplied);
        }

        /// <summary>
        /// Преобразует штатную камеру Pilot в стандартную BCF PerspectiveCamera.
        /// Если замечание находится внутри bim_modelPart с атрибутом bim_transformation,
        /// сначала переводим положение и векторы камеры из координат консолидированной
        /// сцены Pilot в локальные координаты исходной части модели.
        /// </summary>
        public static BcfCamera FromComponents(
            double x, double y, double z,
            double eyeX, double eyeY, double eyeZ,
            double targetX, double targetY, double targetZ,
            bool hasTarget,
            double nativeUpX, double nativeUpY, double nativeUpZ,
            bool hasNativeUp,
            double angle,
            string rawSceneTransformation,
            out bool transformationApplied)
        {
            transformationApplied = false;

            Vector direction;
            var eye = new Vector(eyeX, eyeY, eyeZ);
            var position = new Vector(x, y, z);
            var target = new Vector(targetX, targetY, targetZ);

            // В проверенной версии Pilot EyeX/EyeY/EyeZ является нормализованным
            // направлением взгляда. Оставляем дополнительные варианты на случай другой
            // сериализации: сначала используем View/Pivot, затем Eye как точку.
            if (eye.Length > 0.5 && eye.Length < 1.5)
                direction = eye.Normalized();
            else if (hasTarget && (target - position).Length > 0.000001)
                direction = (target - position).Normalized();
            else if ((eye - position).Length > 0.000001)
                direction = (eye - position).Normalized();
            else
                direction = new Vector(0, 0, -1);

            Vector up;
            var nativeUp = new Vector(nativeUpX, nativeUpY, nativeUpZ);
            if (hasNativeUp && nativeUp.Length > 0.000001)
            {
                up = MakePerpendicularUp(direction, nativeUp);
            }
            else
            {
                var worldUp = Math.Abs(direction.Z) > 0.95
                    ? new Vector(0, 1, 0)
                    : new Vector(0, 0, 1);
                up = MakePerpendicularUp(direction, worldUp);
            }

            double outputX;
            double outputY;
            double outputZ;
            Vector outputDirection;
            Vector outputUp;

            SceneTransformation sceneTransformation;
            if (SceneTransformation.TryParse(rawSceneTransformation, out sceneTransformation))
            {
                double localX;
                double localY;
                double localZ;
                sceneTransformation.ScenePointToLocal(x, y, z, out localX, out localY, out localZ);

                double localDirectionX;
                double localDirectionY;
                double localDirectionZ;
                sceneTransformation.SceneVectorToLocal(
                    direction.X, direction.Y, direction.Z,
                    out localDirectionX, out localDirectionY, out localDirectionZ);

                double localUpX;
                double localUpY;
                double localUpZ;
                sceneTransformation.SceneVectorToLocal(
                    up.X, up.Y, up.Z,
                    out localUpX, out localUpY, out localUpZ);

                // SceneUnitsPerLocalUnit измеряется в миллиметрах сцены Pilot на одну
                // единицу исходной модели. Поэтому LocalUnitToMetres сразу переводит
                // локальные координаты части модели в метры, требуемые BCF.
                var localUnitToMetres = sceneTransformation.LocalUnitToMetres;
                outputX = localX * localUnitToMetres;
                outputY = localY * localUnitToMetres;
                outputZ = localZ * localUnitToMetres;
                outputDirection = new Vector(localDirectionX, localDirectionY, localDirectionZ).Normalized();
                outputUp = MakePerpendicularUp(
                    outputDirection,
                    new Vector(localUpX, localUpY, localUpZ));

                transformationApplied = IsFinite(outputX) && IsFinite(outputY) && IsFinite(outputZ) &&
                                        outputDirection.Length > 0.5 && outputUp.Length > 0.5;
            }
            else
            {
                outputX = x / PilotUnitsPerMetre;
                outputY = y / PilotUnitsPerMetre;
                outputZ = z / PilotUnitsPerMetre;
                outputDirection = direction;
                outputUp = up;
            }

            // Если у замечания есть bim_transformation, но разобрать её не удалось,
            // возвращаем сценовую камеру только как диагностический результат. Экспортёр
            // не должен использовать её для связанного объекта, иначе Renga получит
            // координаты консолидированной сцены вместо координат исходной модели.
            if (!transformationApplied && !string.IsNullOrWhiteSpace(rawSceneTransformation))
            {
                outputX = x / PilotUnitsPerMetre;
                outputY = y / PilotUnitsPerMetre;
                outputZ = z / PilotUnitsPerMetre;
                outputDirection = direction;
                outputUp = up;
            }

            var fieldOfView = angle;
            if (fieldOfView <= Math.PI * 2.0 + 0.001)
                fieldOfView = fieldOfView * 180.0 / Math.PI;
            if (fieldOfView < 1 || fieldOfView > 179)
                fieldOfView = 45;

            return new BcfCamera
            {
                ViewPointX = outputX,
                ViewPointY = outputY,
                ViewPointZ = outputZ,
                DirectionX = outputDirection.X,
                DirectionY = outputDirection.Y,
                DirectionZ = outputDirection.Z,
                UpX = outputUp.X,
                UpY = outputUp.Y,
                UpZ = outputUp.Z,
                FieldOfViewDegrees = fieldOfView
            };
        }

        public static BcfCamera ApplySceneTransformation(
            BcfCamera sceneCamera,
            string rawSceneTransformation,
            out bool transformationApplied)
        {
            transformationApplied = false;
            if (sceneCamera == null || string.IsNullOrWhiteSpace(rawSceneTransformation))
                return sceneCamera;

            SceneTransformation sceneTransformation;
            if (!SceneTransformation.TryParse(rawSceneTransformation, out sceneTransformation))
                return sceneCamera;

            double localX;
            double localY;
            double localZ;
            sceneTransformation.ScenePointToLocal(
                sceneCamera.ViewPointX * PilotUnitsPerMetre,
                sceneCamera.ViewPointY * PilotUnitsPerMetre,
                sceneCamera.ViewPointZ * PilotUnitsPerMetre,
                out localX, out localY, out localZ);

            double localDirectionX;
            double localDirectionY;
            double localDirectionZ;
            sceneTransformation.SceneVectorToLocal(
                sceneCamera.DirectionX, sceneCamera.DirectionY, sceneCamera.DirectionZ,
                out localDirectionX, out localDirectionY, out localDirectionZ);

            double localUpX;
            double localUpY;
            double localUpZ;
            sceneTransformation.SceneVectorToLocal(
                sceneCamera.UpX, sceneCamera.UpY, sceneCamera.UpZ,
                out localUpX, out localUpY, out localUpZ);

            var direction = new Vector(localDirectionX, localDirectionY, localDirectionZ).Normalized();
            var up = MakePerpendicularUp(direction, new Vector(localUpX, localUpY, localUpZ));
            var factor = sceneTransformation.LocalUnitToMetres;

            var result = new BcfCamera
            {
                ViewPointX = localX * factor,
                ViewPointY = localY * factor,
                ViewPointZ = localZ * factor,
                DirectionX = direction.X,
                DirectionY = direction.Y,
                DirectionZ = direction.Z,
                UpX = up.X,
                UpY = up.Y,
                UpZ = up.Z,
                FieldOfViewDegrees = sceneCamera.FieldOfViewDegrees
            };

            transformationApplied = IsFinite(result.ViewPointX) &&
                                    IsFinite(result.ViewPointY) &&
                                    IsFinite(result.ViewPointZ) &&
                                    direction.Length > 0.5 &&
                                    up.Length > 0.5;
            return transformationApplied ? result : sceneCamera;
        }

        public static bool TryGetTransformationSummary(
            string rawSceneTransformation,
            out double translationX,
            out double translationY,
            out double translationZ,
            out double sceneUnitsPerLocalUnit)
        {
            translationX = 0;
            translationY = 0;
            translationZ = 0;
            sceneUnitsPerLocalUnit = 1;

            SceneTransformation transformation;
            if (!SceneTransformation.TryParse(rawSceneTransformation, out transformation))
                return false;

            translationX = transformation.TranslationX;
            translationY = transformation.TranslationY;
            translationZ = transformation.TranslationZ;
            sceneUnitsPerLocalUnit = transformation.SceneUnitsPerLocalUnit;
            return true;
        }

        private static Vector MakePerpendicularUp(Vector direction, Vector preferredUp)
        {
            var upCandidate = preferredUp.Normalized();
            if (upCandidate.Length < 0.5 || Math.Abs(Dot(direction, upCandidate)) > 0.999)
            {
                upCandidate = Math.Abs(direction.Z) > 0.95
                    ? new Vector(0, 1, 0)
                    : new Vector(0, 0, 1);
            }

            var right = Cross(direction, upCandidate).Normalized();
            if (right.Length < 0.5)
            {
                upCandidate = new Vector(0, 1, 0);
                right = Cross(direction, upCandidate).Normalized();
            }

            return Cross(right, direction).Normalized();
        }

        private static double Dot(Vector left, Vector right)
        {
            return left.X * right.X + left.Y * right.Y + left.Z * right.Z;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static BcfCamera DefaultCamera()
        {
            return new BcfCamera
            {
                ViewPointX = 10,
                ViewPointY = -10,
                ViewPointZ = 10,
                DirectionX = -0.577350269,
                DirectionY = 0.577350269,
                DirectionZ = -0.577350269,
                UpX = -0.40824829,
                UpY = 0.40824829,
                UpZ = 0.81649658,
                FieldOfViewDegrees = 45
            };
        }

        private static Vector Cross(Vector left, Vector right)
        {
            return new Vector(
                left.Y * right.Z - left.Z * right.Y,
                left.Z * right.X - left.X * right.Z,
                left.X * right.Y - left.Y * right.X);
        }

        private struct Vector
        {
            public Vector(double x, double y, double z)
            {
                X = x;
                Y = y;
                Z = z;
            }

            public double X { get; }
            public double Y { get; }
            public double Z { get; }
            public double Length { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }

            public Vector Normalized()
            {
                var length = Length;
                return length < 0.000000001 ? new Vector(0, 0, 0) : new Vector(X / length, Y / length, Z / length);
            }

            public static Vector operator -(Vector left, Vector right)
            {
                return new Vector(left.X - right.X, left.Y - right.Y, left.Z - right.Z);
            }
        }
    }
}
