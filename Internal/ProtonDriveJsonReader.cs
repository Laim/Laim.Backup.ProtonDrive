using System.Text.Json;

namespace Laim.Backup.ProtonDrive.Internal
{
    /// <summary>
    /// Reads the JSON returned by the Proton Drive CLI.
    /// </summary>
    internal static class ProtonDriveJsonReader
    {
        /// <summary>
        /// Checks if a folder exists in a directory listing.
        /// </summary>
        public static bool ContainsFolder(string json, string folderName)
        {
            return ContainsNode(json, folderName, "folder", null);
        }

        /// <summary>
        /// Checks if a file exists and, when Proton exposes the original claimed size, verifies that too.
        /// </summary>
        public static bool ContainsFile(string json, string fileName, long expectedSize)
        {
            return ContainsNode(json, fileName, "file", expectedSize);
        }

        private static bool ContainsNode(string json, string expectedName, string expectedType, long? expectedSize)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            using JsonDocument document = JsonDocument.Parse(json);
            return Search(document.RootElement, expectedName, expectedType, expectedSize);
        }

        private static bool Search(JsonElement element, string expectedName, string expectedType, long? expectedSize)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (LooksLikeNode(element, expectedName, expectedType, expectedSize))
                {
                    return true;
                }

                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (Search(property.Value, expectedName, expectedType, expectedSize))
                    {
                        return true;
                    }
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement child in element.EnumerateArray())
                {
                    if (Search(child, expectedName, expectedType, expectedSize))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool LooksLikeNode(JsonElement element, string expectedName, string expectedType, long? expectedSize)
        {
            string? name = TryGetWrappedString(element, "name");

            if (!string.Equals(name, expectedName, StringComparison.Ordinal))
            {
                return false;
            }

            string? type = TryGetWrappedString(element, "type");

            if (!string.IsNullOrWhiteSpace(type) && !string.Equals(type, expectedType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!expectedSize.HasValue)
            {
                return true;
            }

            // Proton's totalStorageSize is the encrypted size, so it is NOT the number we want here.
            // activeRevision.claimedSize is the original size supplied by the upload client.
            long? claimedSize = FindClaimedSize(element);
            return !claimedSize.HasValue || claimedSize.Value == expectedSize.Value;
        }

        private static long? FindClaimedSize(JsonElement element)
        {
            if (!TryGetPropertyCaseInsensitive(element, "activeRevision", out JsonElement activeRevision))
            {
                return null;
            }

            JsonElement revisionValue = UnwrapValue(activeRevision);

            if (revisionValue.ValueKind != JsonValueKind.Object ||
                !TryGetPropertyCaseInsensitive(revisionValue, "claimedSize", out JsonElement claimedSize))
            {
                return null;
            }

            JsonElement sizeValue = UnwrapValue(claimedSize);

            if (sizeValue.ValueKind == JsonValueKind.Number && sizeValue.TryGetInt64(out long size))
            {
                return size;
            }

            return null;
        }

        private static string? TryGetWrappedString(JsonElement element, string propertyName)
        {
            if (!TryGetPropertyCaseInsensitive(element, propertyName, out JsonElement value))
            {
                return null;
            }

            JsonElement unwrappedValue = UnwrapValue(value);
            return unwrappedValue.ValueKind == JsonValueKind.String ? unwrappedValue.GetString() : null;
        }

        private static JsonElement UnwrapValue(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object &&
                TryGetPropertyCaseInsensitive(element, "value", out JsonElement value))
            {
                return value;
            }

            return element;
        }

        private static bool TryGetPropertyCaseInsensitive(JsonElement element, string propertyName, out JsonElement value)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                    {
                        value = property.Value;
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }
    }
}
