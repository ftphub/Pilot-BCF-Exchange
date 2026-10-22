using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PilotBcfExchange.Services
{
    /// <summary>
    /// Преобразует координаты сцены консолидированной модели Pilot обратно
    /// в систему координат исходной части модели. Pilot хранит это преобразование
    /// в служебном атрибуте "bim_transformation" объекта bim_modelPart.
    /// </summary>
    internal sealed class SceneTransformation
    {
        private readonly double[,] _localToScene;
        private readonly double[,] _sceneToLocal;

        private SceneTransformation(double[,] localToScene, double[,] sceneToLocal)
        {
            _localToScene = localToScene;
            _sceneToLocal = sceneToLocal;

            // Координаты камеры Pilot заданы в миллиметрах сцены. Линейная часть матрицы
            // показывает, сколько единиц сцены соответствует одной единице исходной модели.
            // Для обычного IFC в Pilot масштаб равен 1, но учитываем его и для других случаев.
            var sx = Length(localToScene[0, 0], localToScene[0, 1], localToScene[0, 2]);
            var sy = Length(localToScene[1, 0], localToScene[1, 1], localToScene[1, 2]);
            var sz = Length(localToScene[2, 0], localToScene[2, 1], localToScene[2, 2]);
            var valid = new[] { sx, sy, sz }.Where(x => x > 0.000000001).ToArray();
            SceneUnitsPerLocalUnit = valid.Length == 0 ? 1.0 : valid.Average();

            TranslationX = localToScene[3, 0];
            TranslationY = localToScene[3, 1];
            TranslationZ = localToScene[3, 2];
        }

        /// <summary>Количество миллиметров сцены на одну единицу координат исходной модели.</summary>
        public double SceneUnitsPerLocalUnit { get; }

        public double TranslationX { get; }
        public double TranslationY { get; }
        public double TranslationZ { get; }

        public double LocalUnitToMetres
        {
            get { return SceneUnitsPerLocalUnit / 1000.0; }
        }

        public void ScenePointToLocal(
            double x, double y, double z,
            out double localX, out double localY, out double localZ)
        {
            TransformRowVector(_sceneToLocal, x, y, z, 1.0, out localX, out localY, out localZ, out _);
        }

        public void LocalPointToScene(
            double x, double y, double z,
            out double sceneX, out double sceneY, out double sceneZ)
        {
            TransformRowVector(_localToScene, x, y, z, 1.0, out sceneX, out sceneY, out sceneZ, out _);
        }

        public void SceneVectorToLocal(
            double x, double y, double z,
            out double localX, out double localY, out double localZ)
        {
            TransformRowVector(_sceneToLocal, x, y, z, 0.0, out localX, out localY, out localZ, out _);
        }

        public void LocalVectorToScene(
            double x, double y, double z,
            out double sceneX, out double sceneY, out double sceneZ)
        {
            TransformRowVector(_localToScene, x, y, z, 0.0, out sceneX, out sceneY, out sceneZ, out _);
        }

        /// <summary>
        /// Единичное преобразование части модели. Применять только после проверки,
        /// что локальные координаты BIM-геометрии совпадают с координатами сцены Pilot.
        /// </summary>
        public static SceneTransformation CreateVerifiedIdentity()
        {
            var identity = new double[4, 4];
            for (var index = 0; index < 4; index++)
                identity[index, index] = 1.0;

            return new SceneTransformation(identity, (double[,])identity.Clone());
        }

        public static bool TryParse(string raw, out SceneTransformation transformation)
        {
            transformation = null;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            double[,] matrix;
            if (!TryParseModelPartPlacement(raw, out matrix) &&
                !TryParseNamedMatrix(raw, out matrix) &&
                !TryParseFlatMatrix(raw, out matrix) &&
                !TryParseSemicolonDecimalCommaMatrix(raw, out matrix))
                return false;

            // Приводим матрицы с векторами-столбцами к используемому здесь соглашению
            // с векторами-строками. Обычно Pilot/.NET хранит перенос в M41..M43,
            // но поддерживаем и противоположный вариант.
            var rowTranslation = Length(matrix[3, 0], matrix[3, 1], matrix[3, 2]);
            var columnTranslation = Length(matrix[0, 3], matrix[1, 3], matrix[2, 3]);
            if (columnTranslation > rowTranslation * 1.5 && columnTranslation > 0.000001)
                matrix = Transpose(matrix);

            // У однородной матрицы M44 должен быть равен 1. Если сериализатор записал
            // эквивалентную масштабированную матрицу, нормализуем её до обращения.
            var w = matrix[3, 3];
            if (Math.Abs(w) > 0.000000001 && Math.Abs(w - 1.0) > 0.000000001)
            {
                for (var r = 0; r < 4; r++)
                    for (var c = 0; c < 4; c++)
                        matrix[r, c] /= w;
            }

            double[,] inverse;
            if (!TryInvert(matrix, out inverse))
                return false;

            transformation = new SceneTransformation(matrix, inverse);
            return true;
        }


        private static bool TryParseModelPartPlacement(string raw, out double[,] matrix)
        {
            matrix = null;

            // Pilot сериализует bim_transformation как:
            // <ModelPartPlacement><name><double>...</double> x16</name></ModelPartPlacement>.
            // Поэтому читаем только значения <double>, а не все числа из XML.
            var matches = Regex.Matches(
                raw,
                @"<double>\s*(?<v>[-+]?\d+(?:[\.,]\d+)?(?:[eE][-+]?\d+)?)\s*</double>",
                RegexOptions.IgnoreCase);

            if (matches.Count != 16)
                return false;

            var values = new double[16];
            for (var i = 0; i < matches.Count; i++)
            {
                if (!TryParseNumber(matches[i].Groups["v"].Value, out values[i]))
                    return false;
            }

            matrix = FromRowMajor(values);
            return true;
        }

        private static bool TryParseNamedMatrix(string raw, out double[,] matrix)
        {
            matrix = null;
            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var regex = new Regex(
                @"\bM(?<r>[1-4])(?<c>[1-4])\b\s*[:=]\s*[""']?(?<v>[-+]?\d+(?:[\.,]\d+)?(?:[eE][-+]?\d+)?)",
                RegexOptions.IgnoreCase);

            foreach (Match match in regex.Matches(raw))
            {
                double value;
                if (TryParseNumber(match.Groups["v"].Value, out value))
                    values["M" + match.Groups["r"].Value + match.Groups["c"].Value] = value;
            }

            // Полная сериализация Matrix4x4.
            if (values.Count >= 16)
            {
                matrix = new double[4, 4];
                for (var r = 0; r < 4; r++)
                    for (var c = 0; c < 4; c++)
                        matrix[r, c] = values["M" + (r + 1) + (c + 1)];
                return true;
            }

            // Некоторые сериализаторы пропускают последнюю аффинную строку/столбец.
            // Принимаем матрицу 3x4 с M11..M34 и восстанавливаем однородную последнюю строку.
            var hasThreeByFour = true;
            for (var r = 1; r <= 3; r++)
                for (var c = 1; c <= 4; c++)
                    hasThreeByFour &= values.ContainsKey("M" + r + c);

            if (hasThreeByFour)
            {
                matrix = new double[4, 4];
                for (var r = 0; r < 3; r++)
                    for (var c = 0; c < 4; c++)
                        matrix[r, c] = values["M" + (r + 1) + (c + 1)];
                matrix[3, 3] = 1.0;
                return true;
            }

            return false;
        }

        private static bool TryParseFlatMatrix(string raw, out double[,] matrix)
        {
            matrix = null;
            var matches = Regex.Matches(raw, @"[-+]?(?:\d+\.\d+|\d+|\.\d+)(?:[eE][-+]?\d+)?");
            if (matches.Count != 16 && matches.Count != 12)
                return false;

            var values = new double[matches.Count];
            for (var i = 0; i < matches.Count; i++)
            {
                if (!double.TryParse(matches[i].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                    return false;
            }

            if (values.Length == 16)
            {
                matrix = FromRowMajor(values);
                return true;
            }

            // Аффинная матрица 3x4 обычно записана для векторов-столбцов,
            // а перенос находится в четвёртом значении каждой строки. Ниже при необходимости
            // транспонируем её в используемое соглашение с векторами-строками.
            matrix = new double[4, 4];
            for (var r = 0; r < 3; r++)
                for (var c = 0; c < 4; c++)
                    matrix[r, c] = values[r * 4 + c];
            matrix[3, 3] = 1.0;
            return true;
        }

        private static bool TryParseSemicolonDecimalCommaMatrix(string raw, out double[,] matrix)
        {
            matrix = null;
            var pieces = raw.Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var values = new List<double>();
            foreach (var piece in pieces)
            {
                var match = Regex.Match(piece.Trim(), @"[-+]?\d+(?:,\d+)?(?:[eE][-+]?\d+)?");
                if (!match.Success)
                    continue;

                double value;
                if (TryParseNumber(match.Value, out value))
                    values.Add(value);
            }

            if (values.Count != 16)
                return false;

            matrix = FromRowMajor(values.ToArray());
            return true;
        }

        private static bool TryParseNumber(string value, out double result)
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
                return true;

            return double.TryParse(
                value.Replace(',', '.'),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out result);
        }

        private static double[,] FromRowMajor(double[] values)
        {
            var result = new double[4, 4];
            for (var r = 0; r < 4; r++)
                for (var c = 0; c < 4; c++)
                    result[r, c] = values[r * 4 + c];
            return result;
        }

        private static double[,] Transpose(double[,] value)
        {
            var result = new double[4, 4];
            for (var r = 0; r < 4; r++)
                for (var c = 0; c < 4; c++)
                    result[r, c] = value[c, r];
            return result;
        }

        private static bool TryInvert(double[,] source, out double[,] inverse)
        {
            inverse = null;
            var work = new double[4, 8];
            for (var r = 0; r < 4; r++)
            {
                for (var c = 0; c < 4; c++)
                    work[r, c] = source[r, c];
                work[r, 4 + r] = 1.0;
            }

            for (var col = 0; col < 4; col++)
            {
                var pivotRow = col;
                var pivotAbs = Math.Abs(work[pivotRow, col]);
                for (var r = col + 1; r < 4; r++)
                {
                    var candidate = Math.Abs(work[r, col]);
                    if (candidate > pivotAbs)
                    {
                        pivotAbs = candidate;
                        pivotRow = r;
                    }
                }

                if (pivotAbs < 0.000000000001)
                    return false;

                if (pivotRow != col)
                {
                    for (var c = 0; c < 8; c++)
                    {
                        var tmp = work[col, c];
                        work[col, c] = work[pivotRow, c];
                        work[pivotRow, c] = tmp;
                    }
                }

                var pivot = work[col, col];
                for (var c = 0; c < 8; c++)
                    work[col, c] /= pivot;

                for (var r = 0; r < 4; r++)
                {
                    if (r == col)
                        continue;

                    var factor = work[r, col];
                    if (Math.Abs(factor) < 0.000000000001)
                        continue;

                    for (var c = 0; c < 8; c++)
                        work[r, c] -= factor * work[col, c];
                }
            }

            inverse = new double[4, 4];
            for (var r = 0; r < 4; r++)
                for (var c = 0; c < 4; c++)
                    inverse[r, c] = work[r, c + 4];
            return true;
        }

        private static void TransformRowVector(
            double[,] matrix,
            double x, double y, double z, double w,
            out double resultX, out double resultY, out double resultZ, out double resultW)
        {
            resultX = x * matrix[0, 0] + y * matrix[1, 0] + z * matrix[2, 0] + w * matrix[3, 0];
            resultY = x * matrix[0, 1] + y * matrix[1, 1] + z * matrix[2, 1] + w * matrix[3, 1];
            resultZ = x * matrix[0, 2] + y * matrix[1, 2] + z * matrix[2, 2] + w * matrix[3, 2];
            resultW = x * matrix[0, 3] + y * matrix[1, 3] + z * matrix[2, 3] + w * matrix[3, 3];

            if (w != 0.0 && Math.Abs(resultW) > 0.000000001 && Math.Abs(resultW - 1.0) > 0.000000001)
            {
                resultX /= resultW;
                resultY /= resultW;
                resultZ /= resultW;
                resultW = 1.0;
            }
        }

        private static double Length(double x, double y, double z)
        {
            return Math.Sqrt(x * x + y * y + z * z);
        }
    }
}
