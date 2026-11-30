using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace QuestPatcher.Core.Modding
{
    /// <summary>
    /// Used to deserialize the built-in file copy information from JSON.
    /// </summary>
    public class FileCopyInfo
    {
        /// <summary>
        /// Which built-in file copy this is
        /// </summary>
        [JsonRequired]
        public BuiltInFileCopyType Type { get; set; }

        /// <summary>
        /// Path to copy files to/list files from
        /// </summary>
        public string Path { get; set; }


        /// <summary>
        /// List of support file extensions for this file copy destination
        /// </summary>
        public List<string> SupportedExtensions { get; set; }

        [JsonConstructor]
        public FileCopyInfo(BuiltInFileCopyType type, string path, List<string> supportedExtensions)
        {
            Type = type;
            Path = path;
            SupportedExtensions = supportedExtensions;
        }
    }
}
