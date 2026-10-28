using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using Ascon.Pilot.SDK;
using Ascon.Pilot.SDK.Data;
using PilotDataObject = Ascon.Pilot.SDK.IDataObject;

namespace PilotBcfExchange.Services
{
    /// <summary>
    /// Fail-closed adapter: use only a single, type-checked SDK operation for
    /// editing an existing object. On unsupported Pilot SDK configurations,
    /// disable clean-message sync rather than risking orphaned BCF GUIDs.
    /// </summary>
    internal static class MetadataWriter
    {
        private static MethodInfo FindEdit(IObjectModifier modifier, PilotDataObject source)
        {
            if (modifier == null || source == null) return null;
            var candidates = modifier.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Concat(typeof(IObjectModifier).GetMethods())
                .Distinct();
            foreach (var method in candidates)
            {
                if (method.IsGenericMethod) continue;
                var parameters = method.GetParameters();
                if (parameters.Length != 1 ||
                    !typeof(IObjectBuilder).IsAssignableFrom(method.ReturnType))
                    continue;
                // Ascon Pilot SDK exports EditById (not always Edit).
                if (method.Name == "EditById" && parameters[0].ParameterType == typeof(Guid))
                    return method;
                if (method.Name == "Edit" && parameters[0].ParameterType.IsInstanceOfType(source))
                    return method;
            }
            return null;
        }

        public static bool CanEdit(IObjectModifier modifier, PilotDataObject source)
        {
            return FindEdit(modifier, source) != null;
        }

        public static void Save(IObjectModifier modifier, PilotDataObject source, string metadata)
        {
            if (Application.Current != null &&
                !Application.Current.Dispatcher.CheckAccess())
            {
                Application.Current.Dispatcher.Invoke(new Action(() => SaveOnUiThread(modifier, source, metadata)));
            }
            else
                SaveOnUiThread(modifier, source, metadata);
        }

        public static void SaveTextUpdate(IObjectModifier modifier, PilotDataObject source,
            string metadata, string oldTitle, string newTitle, bool changeTitle,
            string newDescription, bool changeDescription)
        {
            Action action = () =>
            {
                // Validate SDK capabilities and attributes BEFORE creating a builder.
                // Avoid leaving an uncommitted builder if the configuration is incomplete.
                if (source == null || source.Type == null || source.Type.Attributes == null)
                    throw new InvalidOperationException("Не удалось прочитать тип замечания Pilot.");
                var supported = source.Type.Attributes.Select(x => x.Name).ToList();
                var titleField = new[] { "description", "text", "name" }
                    .FirstOrDefault(supported.Contains);
                if (changeTitle && titleField == null)
                    throw new InvalidOperationException("Нет редактируемого атрибута заголовка.");
                // Default Pilot-BIM 26.19 has no annotation field. Description
                // lives in the private bcf_exchange_metadata attribute instead.
                if (!supported.Contains(BcfRoundtripMetadata.AttributeName))
                    throw new InvalidOperationException("Нет строкового атрибута BCF-метаданных.");
                var edit = FindEdit(modifier, source);
                if (edit == null)
                    throw new NotSupportedException("SDK не поддерживает редактирование замечания.");
                var arg = edit.GetParameters()[0].ParameterType == typeof(Guid)
                    ? (object)source.Id : source;
                var builder = edit.Invoke(modifier, new[] { arg }) as IObjectBuilder;
                if (builder == null)
                    throw new InvalidOperationException("Не удалось получить редактор замечания.");
                if (changeTitle)
                {
                    builder.SetAttribute(titleField, newTitle ?? string.Empty);
                    foreach (var extra in new[] { "description", "text", "name" }
                        .Where(x => x != titleField))
                    {
                        object current;
                        if (supported.Contains(extra) && source.Attributes.TryGetValue(extra, out current) &&
                            string.Equals(Convert.ToString(current), oldTitle, StringComparison.Ordinal))
                            builder.SetAttribute(extra, newTitle ?? string.Empty);
                    }
                }
                if (changeDescription)
                {
                    if (supported.Contains("annotation"))
                        builder.SetAttribute("annotation", newDescription ?? string.Empty);
                    metadata = BcfRoundtripMetadata.WithPilotDescription(metadata, newDescription);
                }
                builder.SetAttribute(BcfRoundtripMetadata.AttributeName, metadata);
                modifier.Apply();
            };
            if (Application.Current != null && !Application.Current.Dispatcher.CheckAccess())
                Application.Current.Dispatcher.Invoke(action);
            else action();
        }

        private static void SaveOnUiThread(IObjectModifier modifier, PilotDataObject source, string metadata)
        {
            var edit = FindEdit(modifier, source);
            if (edit == null)
                throw new NotSupportedException("SDK не предоставляет совместимый IObjectModifier.EditById(Guid).");
            object argument = edit.GetParameters()[0].ParameterType == typeof(Guid)
                ? (object)source.Id : source;
            var builder = edit.Invoke(modifier, new[] { argument }) as IObjectBuilder;
            if (builder == null)
                throw new InvalidOperationException("SDK не вернул редактор замечания.");
            builder.SetAttribute(BcfRoundtripMetadata.AttributeName, metadata);
            modifier.Apply();
        }
    }
}
