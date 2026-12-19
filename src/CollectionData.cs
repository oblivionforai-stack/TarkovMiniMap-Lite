using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace TarkovMiniMap
{
    internal sealed class CollectionRequirement
    {
        public string Key;
        public string SourceRowKey;
        public string Source;
        public string CardTitle;
        public string SearchText;
        public string RowTitle;
        public string ItemId;
        public string TaskId;
        public string StorylineId;
        public string ObjectiveId;
        public string ModuleId;
        public string Level;
        public string GroupId;
        public int Needed;
        public bool FoundInRaid;
        public bool Collector;
        public string PrestigeLevels;
        public int Have;
        public string SearchIndex;
    }

    internal sealed class CollectionData
    {
        public const string DataFileName = "collection-season-task-hideout.tsv";

        readonly Dictionary<string, int> _unknownProgress = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly HashSet<string> _sourceRowKeys = new HashSet<string>(StringComparer.Ordinal);
        readonly List<CollectionRequirement> _requirements = new List<CollectionRequirement>();
        readonly Dictionary<string, CollectionRequirement> _byProgressKey = new Dictionary<string, CollectionRequirement>(StringComparer.Ordinal);

        public IList<CollectionRequirement> Requirements { get { return _requirements; } }
        public string DataPath { get; private set; }
        public string ProgressPath { get; private set; }

        CollectionData(string dataPath, string progressPath)
        {
            DataPath = dataPath;
            ProgressPath = progressPath;
        }

        public static CollectionData Load(string applicationDirectory)
        {
            if (string.IsNullOrEmpty(applicationDirectory)) throw new ArgumentException(UiText.Get("ApplicationDirectoryMissing"), "applicationDirectory");
            string dataPath = Path.Combine(applicationDirectory, DataFileName);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localAppData)) throw new InvalidOperationException(UiText.Get("AppDataMissing"));
            string progressPath = Path.Combine(localAppData, "TarkovMiniMap", "collection-progress.tsv");

            var data = new CollectionData(dataPath, progressPath);
            data.LoadRequirements();
            data.LoadProgress();
            return data;
        }

        void LoadRequirements()
        {
            if (!File.Exists(DataPath))
                throw new FileNotFoundException(string.Format(UiText.Get("CollectionDataMissing"), DataFileName), DataPath);

            string[] lines = File.ReadAllLines(DataPath, new UTF8Encoding(false, true));
            string schemaLine = null;
            foreach (string candidate in lines)
                if (candidate.TrimStart().StartsWith("# schema=", StringComparison.Ordinal)) { schemaLine = candidate; break; }
            if (schemaLine == null || !string.Equals(schemaLine.Trim(), "# schema=1\tmode=season", StringComparison.Ordinal))
                throw new InvalidDataException(UiText.Get("UnsupportedCollectionData") + DataPath);
            int headerLine = -1;
            string[] headers = null;
            for (int i = 0; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i]) || lines[i].TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;
                headers = lines[i].Split('\t');
                headerLine = i;
                break;
            }
            if (headers == null) throw new InvalidDataException(UiText.Get("CollectionHeaderMissing") + DataPath);

            var columns = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < headers.Length; i++)
            {
                string name = headers[i].Trim();
                if (name.Length == 0 || columns.ContainsKey(name))
                    throw new InvalidDataException(UiText.Get("CollectionInvalidColumn") + name);
                columns.Add(name, i);
            }
            string[] requiredColumns =
            {
                "key", "source", "cardTitle", "searchText", "rowTitle", "needed", "fir",
                "taskId", "storylineId", "objectiveId", "moduleId", "level", "groupId", "itemId",
                "collector", "prestigeLevels",
            };
            foreach (string name in requiredColumns)
                if (!columns.ContainsKey(name)) throw new InvalidDataException(UiText.Get("CollectionColumnMissing") + name);

            for (int lineIndex = headerLine + 1; lineIndex < lines.Length; lineIndex++)
            {
                string raw = lines[lineIndex];
                if (string.IsNullOrWhiteSpace(raw) || raw.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;
                string[] fields = raw.Split('\t');
                if (fields.Length != headers.Length)
                    throw new InvalidDataException(UiText.Get("CollectionLine") + (lineIndex + 1) + UiText.Get("CollectionBadColumnCount"));

                string sourceRowKey = Field(fields, columns, "key");
                string source = Field(fields, columns, "source");
                string taskId = Field(fields, columns, "taskId");
                string storylineId = Field(fields, columns, "storylineId");
                string objectiveId = Field(fields, columns, "objectiveId");
                string moduleId = Field(fields, columns, "moduleId");
                string level = Field(fields, columns, "level");
                string groupId = Field(fields, columns, "groupId");
                string itemId = Field(fields, columns, "itemId");
                int needed;
                string firValue = Field(fields, columns, "fir");
                string collectorValue = Field(fields, columns, "collector");
                if (firValue != "0" && firValue != "1")
                    throw new InvalidDataException(UiText.Get("CollectionLine") + (lineIndex + 1) + UiText.Get("CollectionInvalidFir"));
                if (collectorValue != "0" && collectorValue != "1")
                    throw new InvalidDataException(UiText.Get("CollectionLine") + (lineIndex + 1) + UiText.Get("CollectionInvalidCollector"));
                if (string.IsNullOrWhiteSpace(sourceRowKey))
                    throw new InvalidDataException(UiText.Get("CollectionLine") + (lineIndex + 1) + UiText.Get("CollectionMissingKey"));
                if (!_sourceRowKeys.Add(sourceRowKey))
                    throw new InvalidDataException(UiText.Get("CollectionDuplicateSourceKey") + sourceRowKey);
                if (!int.TryParse(Field(fields, columns, "needed"), NumberStyles.Integer, CultureInfo.InvariantCulture, out needed) || needed < 1)
                    throw new InvalidDataException(UiText.Get("CollectionLine") + (lineIndex + 1) + UiText.Get("CollectionInvalidQuantity"));
                if (source != "task" && source != "hideout")
                    throw new InvalidDataException(UiText.Get("CollectionLine") + (lineIndex + 1) + UiText.Get("CollectionInvalidSource"));

                string progressKey = BuildProgressKey(source, taskId, storylineId, objectiveId, moduleId, level, groupId, itemId);
                if (_byProgressKey.ContainsKey(progressKey))
                    throw new InvalidDataException(UiText.Get("CollectionDuplicateProgressKey") + progressKey);

                var item = new CollectionRequirement
                {
                    Key = progressKey,
                    SourceRowKey = sourceRowKey,
                    Source = source,
                    CardTitle = Field(fields, columns, "cardTitle"),
                    SearchText = Field(fields, columns, "searchText"),
                    RowTitle = Field(fields, columns, "rowTitle"),
                    ItemId = itemId,
                    TaskId = taskId,
                    StorylineId = storylineId,
                    ObjectiveId = objectiveId,
                    ModuleId = moduleId,
                    Level = level,
                    GroupId = groupId,
                    Needed = needed,
                    FoundInRaid = firValue == "1",
                    Collector = collectorValue == "1",
                    PrestigeLevels = Field(fields, columns, "prestigeLevels"),
                };
                item.SearchIndex = string.Join(" ", new[]
                {
                    item.CardTitle, item.SearchText, item.RowTitle, item.ItemId,
                    item.TaskId, item.StorylineId, item.ObjectiveId, item.ModuleId,
                    item.Level, item.GroupId, item.PrestigeLevels,
                }).ToLowerInvariant();
                _requirements.Add(item);
                _byProgressKey.Add(item.Key, item);
            }
        }

        void LoadProgress()
        {
            if (!File.Exists(ProgressPath)) return;
            string[] lines = File.ReadAllLines(ProgressPath, new UTF8Encoding(false, true));
            bool schemaSeen = false, headerSeen = false;
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in lines)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string trimmed = raw.Trim();
                if (trimmed.StartsWith("# schema=", StringComparison.Ordinal))
                {
                    if (schemaSeen || !string.Equals(trimmed, "# schema=1\tmode=season", StringComparison.Ordinal))
                        throw new InvalidDataException(UiText.Get("UnsupportedProgressData") + ProgressPath);
                    schemaSeen = true;
                    continue;
                }
                if (trimmed.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] fields = raw.Split('\t');
                if (fields.Length >= 2 && fields[0] == "key" && fields[1] == "have")
                {
                    if (!schemaSeen || headerSeen)
                        throw new InvalidDataException(UiText.Get("InvalidProgressHeader") + ProgressPath);
                    headerSeen = true;
                    continue;
                }
                if (!schemaSeen || !headerSeen)
                    throw new InvalidDataException(UiText.Get("MissingProgressHeader") + ProgressPath);
                if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]))
                    throw new InvalidDataException(UiText.Get("InvalidProgressFormat") + ProgressPath);
                if (!seenKeys.Add(fields[0]))
                    throw new InvalidDataException(UiText.Get("DuplicateProgressKey") + fields[0]);
                int have;
                if (!int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out have) || have < 0)
                    throw new InvalidDataException(UiText.Get("InvalidProgressQuantity") + ProgressPath);

                CollectionRequirement item;
                if (_byProgressKey.TryGetValue(fields[0], out item))
                    item.Have = Math.Min(have, item.Needed);
                else
                    _unknownProgress[fields[0]] = have;
            }
            if (!schemaSeen || !headerSeen)
                throw new InvalidDataException(UiText.Get("MissingProgressHeader") + ProgressPath);
        }

        public void SaveProgress()
        {
            string directory = Path.GetDirectoryName(ProgressPath);
            if (string.IsNullOrEmpty(directory)) throw new InvalidOperationException(UiText.Get("InvalidProgressPath"));
            Directory.CreateDirectory(directory);
            string tempPath = ProgressPath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.WriteLine("# schema=1\tmode=season");
                    writer.WriteLine("key\thave");
                    foreach (CollectionRequirement item in _requirements)
                    {
                        if (item.Have > 0)
                            writer.WriteLine(item.Key + "\t" + item.Have.ToString(CultureInfo.InvariantCulture));
                    }
                    foreach (KeyValuePair<string, int> pair in _unknownProgress)
                    {
                        if (pair.Value > 0)
                            writer.WriteLine(pair.Key + "\t" + pair.Value.ToString(CultureInfo.InvariantCulture));
                    }
                    writer.Flush();
                    stream.Flush(true);
                }

                if (File.Exists(ProgressPath)) File.Replace(tempPath, ProgressPath, null);
                else File.Move(tempPath, ProgressPath);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { }
                }
            }
        }

        static string BuildProgressKey(string source, string taskId, string storylineId, string objectiveId,
            string moduleId, string level, string groupId, string itemId)
        {
            // Field order is part of the persisted progress-key format. Keep empty positions explicit.
            string[] parts =
            {
                source ?? "", taskId ?? "", storylineId ?? "", objectiveId ?? "",
                moduleId ?? "", level ?? "", groupId ?? "", itemId ?? "",
            };
            foreach (string part in parts)
                if (part.IndexOf('|') >= 0)
                    throw new InvalidDataException(UiText.Get("ReservedKeySeparator"));
            return string.Join("|", parts);
        }

        static string Field(string[] fields, Dictionary<string, int> columns, string name)
        {
            int index;
            return columns.TryGetValue(name, out index) && index < fields.Length ? fields[index] : "";
        }
    }
}
