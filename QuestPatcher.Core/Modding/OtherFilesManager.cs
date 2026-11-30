using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
#if !DEBUG
using Serilog;
#endif

namespace QuestPatcher.Core.Modding
{
    /// <summary>
    /// Allows the management (viewing/deleting) and uploading of files of particular file extensions to particular folders.
    /// For example, a mod may have support for loading a PNG file. The mod can then state this in its manifest, and we use this
    /// information to provide a file manager for the PNG files for this mod.
    /// </summary>
    public class OtherFilesManager
    {
        /// <summary>
        /// The current folders where files may need to be copied to.
        /// </summary>
        public ObservableCollection<FileCopyType> CurrentDestinations { get; }

        /// <param name="debugBridge">Used to fetch the files of each type</param>
        /// <param name="builtInNameProvider">Gets the names of the built-in file copies</param>
        public OtherFilesManager(AndroidDebugBridge debugBridge, Func<BuiltInFileCopyType, (string Singular, string Plural)> builtInNameProvider)
        {
            // Load the file copy paths from resources
            // I put them in there to allow for easier changing, although it makes things a little messier in here
            using var pathsStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("QuestPatcher.Core.Resources.file-copy-paths.json");
            Debug.Assert(pathsStream != null);

            var serializerOptions = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
            };

            var entries = JsonSerializer.Deserialize<List<JsonElement>>(pathsStream, serializerOptions);
            Debug.Assert(entries != null);

            // Deserialize each entry on its own, so that an invalid one can be skipped
            CurrentDestinations = [];
            foreach (var entry in entries)
            {
                FileCopyInfo? info;
                try
                {
                    info = entry.Deserialize<FileCopyInfo>(serializerOptions);
                }
                catch (JsonException ex)
                {
                    HandleInvalidEntry(entry, ex);
                    continue;
                }

                if (info == null)
                {
                    HandleInvalidEntry(entry, null);
                    continue;
                }

                // Passing in the debug bridge to allow fetching the files of each type
                CurrentDestinations.Add(new FileCopyType(debugBridge, info.Type, builtInNameProvider, info.Path, info.SupportedExtensions));
            }
        }

        /// <summary>
        /// Throws in debug builds while logs and skips the entry otherwise.
        /// </summary>
        private static void HandleInvalidEntry(JsonElement entry, Exception? exception)
        {
#if DEBUG
            throw new JsonException($"Invalid built-in file copy entry: {entry.GetRawText()}", exception);
#else
            Log.Warning(exception, "Skipping invalid built-in file copy entry: {Entry}", entry.GetRawText());
#endif
        }

        /// <summary>
        /// Gets the file copy destinations that can support files of the given extension.
        /// </summary>
        /// <param name="extension">The file extension to search for. May be uppercase or lowercase. May or may not be period prefixed.</param>
        /// <returns>The list of file copy destinations that work with the extension.</returns>
        public List<FileCopyType> GetFileCopyTypes(string extension)
        {
            // Sanitise the extension to remove periods and make it lower case
            extension = extension.Replace(".", "").ToLower();

            return CurrentDestinations.Where(copyType => copyType.SupportedExtensions.Contains(extension)).ToList();
        }

        /// <summary>
        /// Adds the given file copy.
        /// </summary>
        /// <param name="type">The <see cref="FileCopyType"/> to add.</param>
        public void RegisterFileCopy(FileCopyType type)
        {
            CurrentDestinations.Add(type);
        }

        /// <summary>
        /// Removes the given file copy.
        /// </summary>
        /// <param name="type">The <see cref="FileCopyType"/> to remove.</param>
        public void RemoveFileCopy(FileCopyType type)
        {
            CurrentDestinations.Remove(type);
        }
    }
}
