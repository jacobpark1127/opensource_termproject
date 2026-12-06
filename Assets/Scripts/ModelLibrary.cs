using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

public enum ModelCategory { Walk, Jump, Navigation }
public enum SavedEntryKind { TrainedModel, SettingsPreset, Leaderboard }
public enum MapOriginKind { Navigation, Course, Leaderboard, NavigationModel }
public enum ResetDataCategory { LeaderboardTechnyong, LeaderboardHuman, Walk, Jump, Navigation, Maps }

[Serializable]
public sealed class SavedMapEntry
{
    public string id;
    public string name;
    public MapOriginKind origin;
    public CharacterKind leaderboardCharacter;
    public string leaderboardId;
    public string sourceModelFileName;
    public int width;
    public int depth;
    public int obstacleCount;
    public int hurdleCount;
    public string fileName;
    public string savedAt;
    public bool isLegacy;

    public bool IsLeaderboard => origin == MapOriginKind.Leaderboard;
    public bool IsNavigationModelMap => origin == MapOriginKind.NavigationModel;
    public bool IsReadOnlySource => IsLeaderboard || IsNavigationModelMap;

    public string SourceTag =>
        origin == MapOriginKind.Leaderboard
            ? $"[리더보드 · {(leaderboardCharacter == CharacterKind.Human ? "사람" : "테크뇽")}]"
        : origin == MapOriginKind.NavigationModel ? "[길찾기 AI]"
        : origin == MapOriginKind.Course ? "[코스]" : "[길찾기]";
}

[Serializable]
sealed class SavedMapIndex
{
    public int version = 1;
    public List<SavedMapEntry> entries = new List<SavedMapEntry>();
}

[Serializable]
public sealed class SavedModelEntry
{
    public string id;
    public string name;
    public ModelCategory category;
    public SavedEntryKind kind;
    public CharacterKind character;
    public LearningMethod navMethod;
    public string summary;
    public string fileName;
    public string savedAt;
    public bool isLegacy;
    public bool hasModel = true;
    public string leaderboardId;

    public string SourceTag =>
        kind == SavedEntryKind.SettingsPreset ? "[설정]"
        : kind == SavedEntryKind.Leaderboard ? "[리더보드]"
        : "[학습]";
}

[Serializable]
sealed class SavedModelIndex
{
    public int version = 1;
    public List<SavedModelEntry> entries = new List<SavedModelEntry>();
}

[Serializable]
public sealed class LeaderboardEntry
{
    public string id;
    public string recordName;
    public CharacterKind character;
    public string courseName;
    public float timeSeconds;
    public float distance;
    public int collisions;
    public string jumpSummary;
    public string walkLabel;
    public string jumpLabel;
    public string navLabel;
    public MotorSource walkSource;
    public MotorSource jumpSource;
    public CourseNavMode navMode;
    public SearchMethod courseSearch;
    public LearningMethod courseRecommendedAi;
    public bool hasWalkModel;
    public bool hasJumpModel;
    public bool hasNavModel;
    public string savedAt;
}

[Serializable]
public sealed class LeaderboardSnapshot
{
    public int version = 1;
    public bool hasWalkModel;
    public MotorModel walkModel;
    public bool hasWalkSettings;
    public MotorSettings walkSettings;
    public Vector2 walkTarget;
    public bool walkShowAllEpisodes;
    public bool hasJumpModel;
    public MotorModel jumpModel;
    public bool hasJumpSettings;
    public MotorSettings jumpSettings;
    public bool jumpShowAllEpisodes;
    public bool hasNavModel;
    public NavigationModel navModel;
    public bool hasNavSettings;
    public SimulationView.NavigationPreferences navSettings;
    public bool hasCourseMap;
    public MapData courseMap;
    public float courseTimeLimit;
}

[Serializable]
sealed class LeaderboardFile
{
    public int version = 1;
    public List<LeaderboardEntry> entries = new List<LeaderboardEntry>();
}

/// <summary>
/// 이름 기반 다중 모델 저장/목록/삭제(기존 단일 저장 파일 호환 포함)와
/// 최종 장애물 달리기 캐릭터별 상위 5개 리더보드 및 모델 스냅샷 영구 저장을 관리한다.
/// </summary>
public static class ModelLibrary
{
    public const int MaxLeaderboardEntries = 5;
    const string IndexFile = "model-library";
    const string MapIndexFile = "map-library";
    const string LeaderboardFileName = "course-leaderboard";

    static string CharacterName(CharacterKind ch) => ch == CharacterKind.Human ? "사람" : "테크뇽";
    static string LearningMethodName(LearningMethod method) =>
        Enum.IsDefined(typeof(LearningMethod), method) ? SimulationView.LearningNames[(int)method] : "AI";

    static string RootFolder => Path.GetFullPath(Path.Combine(Application.persistentDataPath, "Technyong"));

    public static string SanitizeName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw.Trim())
        {
            if (char.IsControl(c) || Array.IndexOf(invalid, c) >= 0) continue;
            sb.Append(c);
        }
        string cleaned = sb.ToString().Trim();
        if (cleaned.Length > 40) cleaned = cleaned.Substring(0, 40).Trim();
        return cleaned;
    }

    static string SafeRelativePath(string relativeName) =>
        DataFiles.SafePathUnderRoot(relativeName);

    static bool TrySafeRelativePath(string relativeName, out string fullPath)
    {
        try
        {
            fullPath = SafeRelativePath(relativeName);
            return true;
        }
        catch
        {
            fullPath = null;
            return false;
        }
    }

    static bool RelativeFileExists(string relativeName) =>
        TrySafeRelativePath(relativeName, out string fullPath) && File.Exists(fullPath);

    static void SaveRelative<T>(string relativeName, T value)
    {
        DataFiles.WriteJsonAtomic(SafeRelativePath(relativeName), value);
    }

    static T LoadRelative<T>(string relativeName) where T : class
    {
        string path = SafeRelativePath(relativeName);
        if (!File.Exists(path)) return null;
        return JsonUtility.FromJson<T>(File.ReadAllText(path));
    }

    static void DeleteRelative(string relativeName)
    {
        if (string.IsNullOrEmpty(relativeName)) return;
        try
        {
            string path = SafeRelativePath(relativeName);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (InvalidDataException) { }
    }

    static SavedModelIndex LoadIndex()
    {
        try
        {
            var idx = LoadRelative<SavedModelIndex>(IndexFile);
            if (idx != null && idx.entries != null) return idx;
        }
        catch { }
        return new SavedModelIndex();
    }

    static void SaveIndex(SavedModelIndex idx) => SaveRelative(IndexFile, idx);
    static void TrySaveIndex(SavedModelIndex idx) { try { SaveIndex(idx); } catch { } }

    public static string LegacyMotorFileName(MotorTask task, CharacterKind ch) =>
        (task == MotorTask.Walk ? "walk-model-" : "jump-model-") + (ch == CharacterKind.Human ? "human" : "technyong");

    public static string SuggestMotorName(MotorTask task, CharacterKind ch)
    {
        string prefix = $"{(ch == CharacterKind.Human ? "사람" : "테크뇽")}_{(task == MotorTask.Walk ? "걷기" : "점프")}";
        var existing = new HashSet<string>(ListUnifiedMotorEntries(task, ch).Select(e => e.name), StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 999; i++)
        {
            string candidate = $"{prefix}_{i:00}";
            if (!existing.Contains(candidate)) return candidate;
        }
        return $"{prefix}_{DateTime.Now:HHmmss}";
    }

    public static string SuggestMotorSettingsName(MotorTask task, CharacterKind ch)
    {
        string prefix = $"{(ch == CharacterKind.Human ? "사람" : "테크뇽")}_{(task == MotorTask.Walk ? "걷기" : "점프")}_설정";
        var existing = new HashSet<string>(ListUnifiedMotorEntries(task, ch).Select(e => e.name), StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 999; i++)
        {
            string candidate = $"{prefix}_{i:00}";
            if (!existing.Contains(candidate)) return candidate;
        }
        return $"{prefix}_{DateTime.Now:HHmmss}";
    }

    public static string SuggestNavigationName(LearningMethod method, ContinuousMap map)
    {
        string methodLabel = SimulationView.LearningNames[(int)method];
        string mapTag = DescribeCourseName(map, shortTag: true);
        string prefix = $"{methodLabel}_{mapTag}";
        var existing = new HashSet<string>(ListUnifiedNavigationEntries().Select(e => e.name), StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 999; i++)
        {
            string candidate = $"{prefix}_{i:00}";
            if (!existing.Contains(candidate)) return candidate;
        }
        return $"{prefix}_{DateTime.Now:HHmmss}";
    }

    public static string SuggestNavigationSettingsName(LearningMethod method, ContinuousMap map)
    {
        string methodLabel = SimulationView.LearningNames[(int)method];
        string mapTag = DescribeCourseName(map, shortTag: true);
        string prefix = $"{methodLabel}_{mapTag}_설정";
        var existing = new HashSet<string>(ListUnifiedNavigationEntries().Select(e => e.name), StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 999; i++)
        {
            string candidate = $"{prefix}_{i:00}";
            if (!existing.Contains(candidate)) return candidate;
        }
        return $"{prefix}_{DateTime.Now:HHmmss}";
    }

    public static string SuggestLeaderboardName(CharacterKind ch, ContinuousMap courseMap, float timeSeconds)
    {
        string chTag = ch == CharacterKind.Human ? "사람" : "테크뇽";
        string mapTag = DescribeCourseName(courseMap, shortTag: true);
        return $"{chTag}_{mapTag}_{timeSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s";
    }

    public static string DescribeCourseName(ContinuousMap map, bool shortTag = false)
    {
        if (map == null) return shortTag ? "코스" : "커스텀 코스";
        string key = map.MapKey();
        string openKey = RunningCourse.MapWithoutHurdles(map).MapKey();
        string c1 = RunningCourse.CreateMap(0).MapKey();
        string c1Open = RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(0)).MapKey();
        if (key == c1 || openKey == c1Open) return shortTag ? "코스1" : "추천 코스 1 (기본)";

        string c2 = RunningCourse.CreateMap(1).MapKey();
        string c2Open = RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(1)).MapKey();
        if (key == c2 || openKey == c2Open) return shortTag ? "코스2" : "추천 코스 2 (갈림길)";

        return shortTag ? $"맵{map.Width}x{map.Depth}" : $"커스텀 코스 ({map.Width}×{map.Depth})";
    }

    public static bool ModelNameExists(ModelCategory category, string rawName, CharacterKind? character = null)
    {
        string name = SanitizeName(rawName);
        if (string.IsNullOrEmpty(name)) return false;
        var idx = LoadIndex();
        return idx.entries.Any(e =>
            e != null &&
            e.category == category &&
            (!character.HasValue || e.character == character.Value) &&
            string.Equals(e.name, name, StringComparison.OrdinalIgnoreCase));
    }

    public static SavedModelEntry SaveMotorModel(string rawName, MotorTask task, CharacterKind ch,
        MotorModel model, bool overwrite, out string finalName,
        SavedEntryKind kind = SavedEntryKind.TrainedModel)
    {
        if (model == null) throw new InvalidOperationException("저장할 모델 데이터가 없습니다.");
        string name = SanitizeName(rawName);
        if (string.IsNullOrEmpty(name)) throw new InvalidOperationException("저장할 이름을 입력하세요.");

        var category = task == MotorTask.Walk ? ModelCategory.Walk : ModelCategory.Jump;
        var idx = LoadIndex();
        var dup = idx.entries.FirstOrDefault(e =>
            e != null && e.category == category && e.character == ch &&
            string.Equals(e.name, name, StringComparison.OrdinalIgnoreCase));

        if (dup != null && !overwrite)
        {
            name = MakeUniqueName(name, idx.entries.Where(e => e != null && e.category == category && e.character == ch).Select(e => e.name));
            dup = null;
        }

        bool hasModel = model.Compatible(task, ch);
        string id = dup != null ? dup.id : $"{(task == MotorTask.Walk ? "walk" : "jump")}_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        string fileName = dup != null ? dup.fileName : Path.Combine("models", id);
        string chName = ch == CharacterKind.Human ? "사람" : "테크뇽";
        string summary = kind == SavedEntryKind.SettingsPreset
            ? (hasModel ? $"{chName} · 설정+{model.completedPairs}쌍" : $"{chName} · 학습 설정")
            : $"{chName} · {model.completedPairs}쌍 갱신";
        string now = DateTime.Now.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

        bool wasModel = dup != null && dup.hasModel;
        SaveRelative(fileName, model);

        if (dup != null)
        {
            dup.kind = kind;
            dup.hasModel = hasModel;
            dup.summary = summary;
            dup.savedAt = now;
            idx.entries.Remove(dup);
            idx.entries.Insert(0, dup);
            SaveIndex(idx);
            if (hasModel) DataFiles.Save(LegacyMotorFileName(task, ch), model);
            else if (wasModel) SyncLegacyModelFile(idx, category, ch);
            finalName = dup.name;
            return dup;
        }

        if (hasModel)
            DataFiles.Save(LegacyMotorFileName(task, ch), model);

        var entry = new SavedModelEntry
        {
            id = id,
            name = name,
            category = category,
            kind = kind,
            character = ch,
            summary = summary,
            fileName = fileName,
            savedAt = now,
            isLegacy = false,
            hasModel = hasModel
        };
        idx.entries.Insert(0, entry);
        SaveIndex(idx);
        finalName = name;
        return entry;
    }

    public static SavedModelEntry SaveMotorSettingsEntry(string rawName, MotorTask task, CharacterKind ch,
        MotorSettings settings, Vector2 walkTarget, bool showAllEpisodes, MotorModel trainedModelOrNull,
        bool overwrite, out string finalName)
    {
        if (settings == null) throw new InvalidOperationException("저장할 설정이 없습니다.");
        bool hasTrained = trainedModelOrNull != null && trainedModelOrNull.Compatible(task, ch);
        var bundle = new MotorModel
        {
            character = ch,
            rig = MotorRig.LayoutFor(ch),
            environment = MotorModel.EnvironmentFor(task, ch),
            task = task,
            trainingStart = hasTrained ? trainedModelOrNull.trainingStart : Vector2.zero,
            trainingGoal = task == MotorTask.Walk ? walkTarget : (hasTrained ? trainedModelOrNull.trainingGoal : Vector2.zero),
            maxEpisodeTicks = settings.steps,
            completedPairs = hasTrained ? trainedModelOrNull.completedPairs : 0,
            weights = hasTrained ? (float[])trainedModelOrNull.weights.Clone() : null,
            hasTrainedWeights = hasTrained,
            hasSettings = true,
            savedSettings = CloneMotorSettings(settings),
            savedWalkTarget = walkTarget,
            savedShowAllEpisodes = showAllEpisodes
        };
        return SaveMotorModel(rawName, task, ch, bundle, overwrite, out finalName, SavedEntryKind.SettingsPreset);
    }

    public static MotorSettings CloneMotorSettings(MotorSettings src)
    {
        if (src == null) return null;
        return new MotorSettings
        {
            episodes = src.episodes,
            steps = src.steps,
            speed = src.speed,
            rate = src.rate,
            progress = src.progress,
            balance = src.balance,
            fall = src.fall,
            effort = src.effort,
            height = src.height,
            landing = src.landing,
            initial = src.initial != null ? (float[])src.initial.Clone() : null,
            manual = src.manual,
            earlyStopping = src.earlyStopping
        };
    }

    public static SavedModelEntry SaveNavigationModel(string rawName, NavigationModel model,
        ContinuousMap map, bool overwrite, out string finalName,
        SavedEntryKind kind = SavedEntryKind.TrainedModel)
    {
        if (model == null) throw new InvalidOperationException("저장할 길찾기 데이터가 없습니다.");
        if (!Enum.IsDefined(typeof(LearningMethod), model.method))
            throw new InvalidDataException("유효하지 않은 길찾기 알고리즘입니다.");
        if (kind == SavedEntryKind.TrainedModel)
            model.Validate();
        string name = SanitizeName(rawName);
        if (string.IsNullOrEmpty(name)) throw new InvalidOperationException("저장할 이름을 입력하세요.");

        var idx = LoadIndex();
        var dup = idx.entries.FirstOrDefault(e =>
            e != null && e.category == ModelCategory.Navigation &&
            string.Equals(e.name, name, StringComparison.OrdinalIgnoreCase));

        if (dup != null && !overwrite)
        {
            name = MakeUniqueName(name, idx.entries.Where(e => e != null && e.category == ModelCategory.Navigation).Select(e => e.name));
            dup = null;
        }

        bool hasModel = model.HasTrainedPolicy();
        if (map != null && !model.hasSavedMap)
        {
            model.hasSavedMap = true;
            model.savedMap = MapData.Capture(map);
        }
        string id = dup != null ? dup.id : $"nav_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        string fileName = dup != null ? dup.fileName : Path.Combine("models", id);
        string methodName = LearningMethodName(model.method);
        string mapTag = DescribeCourseName(map, shortTag: true);
        string summary = kind == SavedEntryKind.SettingsPreset
            ? (hasModel ? $"{methodName} · 설정+모델 · {mapTag}" : $"{methodName} · 학습 설정 · {mapTag}")
            : $"{methodName} · {mapTag}";
        string now = DateTime.Now.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

        bool wasModel = dup != null && dup.hasModel;
        SaveRelative(fileName, model);

        if (dup != null)
        {
            dup.kind = kind;
            dup.hasModel = hasModel;
            dup.navMethod = model.method;
            dup.summary = summary;
            dup.savedAt = now;
            idx.entries.Remove(dup);
            idx.entries.Insert(0, dup);
            SaveIndex(idx);
            if (hasModel) DataFiles.Save("navigation-model", model);
            else if (wasModel) SyncLegacyModelFile(idx, ModelCategory.Navigation, CharacterKind.Technyong);
            finalName = dup.name;
            return dup;
        }

        if (hasModel)
            DataFiles.Save("navigation-model", model);

        var entry = new SavedModelEntry
        {
            id = id,
            name = name,
            category = ModelCategory.Navigation,
            kind = kind,
            navMethod = model.method,
            summary = summary,
            fileName = fileName,
            savedAt = now,
            isLegacy = false,
            hasModel = hasModel
        };
        idx.entries.Insert(0, entry);
        SaveIndex(idx);
        finalName = name;
        return entry;
    }

    public static SavedModelEntry SaveNavigationSettingsEntry(string rawName,
        SimulationView.NavigationPreferences prefs, NavigationModel trainedModelOrNull,
        ContinuousMap map, bool overwrite, out string finalName)
    {
        if (prefs == null) throw new InvalidOperationException("저장할 길찾기 설정이 없습니다.");
        bool mapMatches = map == null || (trainedModelOrNull != null && trainedModelOrNull.MatchesMapKey(map));
        bool hasTrained = trainedModelOrNull != null && trainedModelOrNull.method == prefs.learning &&
                          trainedModelOrNull.HasTrainedPolicy() && mapMatches;
        var bundle = new NavigationModel
        {
            method = prefs.learning,
            mapKey = hasTrained ? trainedModelOrNull.mapKey : (map != null ? map.MapKey() : ""),
            maxSteps = hasTrained ? trainedModelOrNull.maxSteps : 120,
            bins = hasTrained ? trainedModelOrNull.bins : 0,
            parameters = hasTrained ? (float[])trainedModelOrNull.parameters.Clone() : null,
            legacyAngles = hasTrained && trainedModelOrNull.legacyAngles,
            cardinalOnly = hasTrained && trainedModelOrNull.cardinalOnly,
            hasTrainedWeights = hasTrained,
            hasSettings = true,
            savedSettings = prefs,
            hasSavedMap = map != null,
            savedMap = map != null ? MapData.Capture(map) : null
        };
        return SaveNavigationModel(rawName, bundle, map, overwrite, out finalName, SavedEntryKind.SettingsPreset);
    }

    static string MakeUniqueName(string baseName, IEnumerable<string> existingNames)
    {
        var set = new HashSet<string>(existingNames, StringComparer.OrdinalIgnoreCase);
        for (int i = 2; i <= 999; i++)
        {
            string candidate = $"{baseName}_{i}";
            if (!set.Contains(candidate)) return candidate;
        }
        return $"{baseName}_{DateTime.Now:HHmmss}";
    }

    public static List<SavedModelEntry> ListMotorModels(MotorTask task, CharacterKind ch)
    {
        var category = task == MotorTask.Walk ? ModelCategory.Walk : ModelCategory.Jump;
        var idx = LoadIndex();
        var list = new List<SavedModelEntry>();
        bool dirty = false;

        for (int i = idx.entries.Count - 1; i >= 0; i--)
        {
            var e = idx.entries[i];
            if (e == null || !RelativeFileExists(e.fileName))
            {
                idx.entries.RemoveAt(i);
                dirty = true;
            }
        }
        if (dirty) TrySaveIndex(idx);

        foreach (var e in idx.entries)
            if (e.category == category && e.character == ch && e.hasModel)
                list.Add(e);

        // 기존 단일 파일이 남아 있고 목록이 비어 있거나 별도 레거시 파일이 존재하는 경우 호환 항목 추가
        string legacyFile = LegacyMotorFileName(task, ch);
        if (list.Count == 0 && File.Exists(SafeRelativePath(legacyFile)))
        {
            try
            {
                var legacy = LoadRelative<MotorModel>(legacyFile);
                if (legacy != null && legacy.Compatible(task, ch))
                {
                    list.Add(new SavedModelEntry
                    {
                        id = "legacy_" + legacyFile,
                        name = $"기본 저장 {(task == MotorTask.Walk ? "걷기" : "점프")} 모델",
                        category = category,
                        character = ch,
                        summary = $"{(ch == CharacterKind.Human ? "사람" : "테크뇽")} · {legacy.completedPairs}쌍 (기존 저장)",
                        fileName = legacyFile,
                        savedAt = "",
                        isLegacy = true
                    });
                }
            }
            catch { }
        }
        return list;
    }

    public static List<SavedModelEntry> ListNavigationModels()
    {
        var idx = LoadIndex();
        var list = new List<SavedModelEntry>();
        bool dirty = false;

        for (int i = idx.entries.Count - 1; i >= 0; i--)
        {
            var e = idx.entries[i];
            if (e == null || !RelativeFileExists(e.fileName))
            {
                idx.entries.RemoveAt(i);
                dirty = true;
            }
        }
        if (dirty) TrySaveIndex(idx);

        foreach (var e in idx.entries)
            if (e.category == ModelCategory.Navigation && e.hasModel)
                list.Add(e);

        if (list.Count == 0 && File.Exists(SafeRelativePath("navigation-model")))
        {
            try
            {
                var legacy = LoadRelative<NavigationModel>("navigation-model");
                if (legacy != null)
                {
                    legacy.Validate();
                    list.Add(new SavedModelEntry
                    {
                        id = "legacy_navigation",
                        name = "기본 저장 길찾기 AI",
                        category = ModelCategory.Navigation,
                        navMethod = legacy.method,
                        summary = $"{SimulationView.LearningNames[(int)legacy.method]} (기존 저장)",
                        fileName = "navigation-model",
                        savedAt = "",
                        isLegacy = true
                    });
                }
            }
            catch { }
        }
        return list;
    }

    public static List<SavedModelEntry> ListUnifiedMotorEntries(MotorTask task, CharacterKind ch, bool requireTrainedModel = false)
    {
        var category = task == MotorTask.Walk ? ModelCategory.Walk : ModelCategory.Jump;
        var idx = LoadIndex();
        var list = new List<SavedModelEntry>();
        bool dirty = false;

        for (int i = idx.entries.Count - 1; i >= 0; i--)
        {
            var e = idx.entries[i];
            if (e == null || !RelativeFileExists(e.fileName))
            {
                idx.entries.RemoveAt(i);
                dirty = true;
            }
        }
        if (dirty) TrySaveIndex(idx);

        foreach (var e in idx.entries)
        {
            if (e.category != category || e.character != ch) continue;
            if (requireTrainedModel && !e.hasModel) continue;
            list.Add(e);
        }

        // 레거시 단일 모델 파일 호환
        string legacyFile = LegacyMotorFileName(task, ch);
        if (!list.Any(e => e.hasModel) && File.Exists(SafeRelativePath(legacyFile)))
        {
            try
            {
                var legacy = LoadRelative<MotorModel>(legacyFile);
                if (legacy != null && legacy.Compatible(task, ch))
                {
                    list.Add(new SavedModelEntry
                    {
                        id = "legacy_" + legacyFile,
                        name = $"기본 저장 {(task == MotorTask.Walk ? "걷기" : "점프")} 모델",
                        category = category,
                        kind = SavedEntryKind.TrainedModel,
                        character = ch,
                        summary = $"{(ch == CharacterKind.Human ? "사람" : "테크뇽")} · {legacy.completedPairs}쌍 (기존 저장)",
                        fileName = legacyFile,
                        savedAt = "",
                        isLegacy = true,
                        hasModel = true
                    });
                }
            }
            catch { }
        }

        // 리더보드 저장 항목 통합 포함 (해당 캐릭터 상위 5개 기준)
        foreach (var lb in ListLeaderboard(ch))
        {
            var snap = LoadLeaderboardSnapshot(lb.id);
            if (snap == null) continue;
            var taskModel = task == MotorTask.Walk ? snap.walkModel : snap.jumpModel;
            bool hasTaskModel = (task == MotorTask.Walk ? snap.hasWalkModel : snap.hasJumpModel) &&
                                taskModel != null && taskModel.Compatible(task, ch);
            var taskSettings = task == MotorTask.Walk ? snap.walkSettings : snap.jumpSettings;
            bool hasTaskSettings = (task == MotorTask.Walk ? snap.hasWalkSettings : snap.hasJumpSettings) &&
                                   SimulationView.ValidMotorSettings(taskSettings);
            if (requireTrainedModel && !hasTaskModel) continue;
            if (!hasTaskModel && !hasTaskSettings) continue;
            list.Add(new SavedModelEntry
            {
                id = "lb_entry_" + lb.id + "_" + task,
                name = lb.recordName,
                category = category,
                kind = SavedEntryKind.Leaderboard,
                character = lb.character,
                summary = $"{lb.courseName} · {lb.timeSeconds:F2}초" + (hasTaskModel ? " · 모델 포함" : " · 설정 포함"),
                savedAt = lb.savedAt,
                hasModel = hasTaskModel,
                leaderboardId = lb.id
            });
        }
        return list;
    }

    public static List<SavedModelEntry> ListUnifiedNavigationEntries(bool requireTrainedModel = false)
    {
        var idx = LoadIndex();
        var list = new List<SavedModelEntry>();
        bool dirty = false;

        for (int i = idx.entries.Count - 1; i >= 0; i--)
        {
            var e = idx.entries[i];
            if (e == null || !RelativeFileExists(e.fileName))
            {
                idx.entries.RemoveAt(i);
                dirty = true;
            }
        }
        if (dirty) TrySaveIndex(idx);

        foreach (var e in idx.entries)
        {
            if (e.category != ModelCategory.Navigation) continue;
            if (requireTrainedModel && !e.hasModel) continue;
            list.Add(e);
        }

        if (!list.Any(e => e.hasModel) && File.Exists(SafeRelativePath("navigation-model")))
        {
            try
            {
                var legacy = LoadRelative<NavigationModel>("navigation-model");
                if (legacy != null && legacy.HasTrainedPolicy())
                {
                    list.Add(new SavedModelEntry
                    {
                        id = "legacy_navigation",
                        name = "기본 저장 길찾기 AI",
                        category = ModelCategory.Navigation,
                        kind = SavedEntryKind.TrainedModel,
                        navMethod = legacy.method,
                        summary = $"{SimulationView.LearningNames[(int)legacy.method]} (기존 저장)",
                        fileName = "navigation-model",
                        savedAt = "",
                        isLegacy = true,
                        hasModel = true
                    });
                }
            }
            catch { }
        }

        // 리더보드 저장 항목 통합 포함 (테크뇽·사람 각 상위 5개 모두 포함)
        foreach (var lb in ListLeaderboard())
        {
            var snap = LoadLeaderboardSnapshot(lb.id);
            bool hasNavModel = lb.hasNavModel && snap != null && snap.hasNavModel && snap.navModel != null && snap.navModel.HasTrainedPolicy();
            bool hasNavSettings = snap != null && snap.hasNavSettings && IsValidNavPreferences(snap.navSettings);
            if (requireTrainedModel && !hasNavModel) continue;
            if (!hasNavModel && !hasNavSettings) continue;
            LearningMethod method = hasNavModel
                ? snap.navModel.method
                : (hasNavSettings ? snap.navSettings.learning
                    : (Enum.IsDefined(typeof(LearningMethod), lb.courseRecommendedAi) ? lb.courseRecommendedAi : LearningMethod.Dqn));
            list.Add(new SavedModelEntry
            {
                id = "lb_entry_" + lb.id + "_nav",
                name = lb.recordName,
                category = ModelCategory.Navigation,
                kind = SavedEntryKind.Leaderboard,
                character = lb.character,
                navMethod = method,
                summary = $"{CharacterName(lb.character)} · {LearningMethodName(method)} · {lb.courseName} · {lb.timeSeconds:F2}초" + (hasNavModel ? " · 모델 포함" : " · 설정 포함"),
                savedAt = lb.savedAt,
                hasModel = hasNavModel,
                leaderboardId = lb.id
            });
        }
        return list;
    }

    public static MotorModel LoadMotorBundle(SavedModelEntry entry, MotorTask expectedTask, CharacterKind expectedChar)
    {
        if (entry == null) throw new InvalidDataException("선택된 항목이 없습니다.");
        if (entry.kind == SavedEntryKind.Leaderboard)
        {
            var snap = LoadLeaderboardSnapshot(entry.leaderboardId);
            if (snap == null) throw new InvalidDataException("리더보드 스냅샷을 찾을 수 없습니다.");
            var m = expectedTask == MotorTask.Walk ? snap.walkModel : snap.jumpModel;
            bool hasModel = (expectedTask == MotorTask.Walk ? snap.hasWalkModel : snap.hasJumpModel) && m != null && m.Compatible(expectedTask, expectedChar);
            bool hasSet = (expectedTask == MotorTask.Walk ? snap.hasWalkSettings : snap.hasJumpSettings) &&
                          SimulationView.ValidMotorSettings(expectedTask == MotorTask.Walk ? snap.walkSettings : snap.jumpSettings);
            var set = expectedTask == MotorTask.Walk ? snap.walkSettings : snap.jumpSettings;
            if (hasModel)
            {
                if (!m.hasSettings && hasSet)
                {
                    m.hasSettings = true;
                    m.savedSettings = CloneMotorSettings(set);
                    m.savedWalkTarget = snap.walkTarget;
                    m.savedShowAllEpisodes = expectedTask == MotorTask.Walk ? snap.walkShowAllEpisodes : snap.jumpShowAllEpisodes;
                }
                return m;
            }
            if (hasSet)
            {
                return new MotorModel
                {
                    character = expectedChar,
                    rig = MotorRig.LayoutFor(expectedChar),
                    environment = MotorModel.EnvironmentFor(expectedTask, expectedChar),
                    task = expectedTask,
                    hasTrainedWeights = false,
                    hasSettings = true,
                    savedSettings = CloneMotorSettings(set),
                    savedWalkTarget = snap.walkTarget,
                    savedShowAllEpisodes = expectedTask == MotorTask.Walk ? snap.walkShowAllEpisodes : snap.jumpShowAllEpisodes
                };
            }
            throw new InvalidDataException("리더보드 항목에 복원 가능한 모델 또는 설정이 없습니다.");
        }

        var loaded = LoadRelative<MotorModel>(entry.fileName);
        if (loaded == null) throw new InvalidDataException("저장된 파일을 읽을 수 없습니다.");
        if (!loaded.Compatible(expectedTask, expectedChar) && !loaded.HasValidSettings(expectedTask, expectedChar))
            throw new InvalidDataException("저장된 항목이 현재 캐릭터 또는 과제와 호환되지 않습니다.");
        return loaded;
    }

    public static NavigationModel LoadNavigationBundle(SavedModelEntry entry)
    {
        if (entry == null) throw new InvalidDataException("선택된 항목이 없습니다.");
        if (entry.kind == SavedEntryKind.Leaderboard)
        {
            var snap = LoadLeaderboardSnapshot(entry.leaderboardId);
            if (snap == null) throw new InvalidDataException("리더보드 스냅샷을 찾을 수 없습니다.");
            bool hasValidNavSettings = snap.hasNavSettings && IsValidNavPreferences(snap.navSettings);
            if (snap.hasNavModel && snap.navModel != null && snap.navModel.HasTrainedPolicy())
            {
                if (!snap.navModel.hasSettings && hasValidNavSettings)
                {
                    snap.navModel.hasSettings = true;
                    snap.navModel.savedSettings = snap.navSettings;
                }
                if (!snap.navModel.hasSavedMap && snap.hasCourseMap && snap.courseMap != null)
                {
                    try
                    {
                        var navMap = RunningCourse.MapWithoutHurdles(snap.courseMap.Restore());
                        snap.navModel.hasSavedMap = true;
                        snap.navModel.savedMap = MapData.Capture(navMap);
                    }
                    catch { }
                }
                return snap.navModel;
            }
            if (hasValidNavSettings)
            {
                MapData navMapData = null;
                if (snap.hasCourseMap && snap.courseMap != null)
                {
                    try { navMapData = MapData.Capture(RunningCourse.MapWithoutHurdles(snap.courseMap.Restore())); }
                    catch { }
                }
                return new NavigationModel
                {
                    method = snap.navSettings.learning,
                    hasTrainedWeights = false,
                    hasSettings = true,
                    savedSettings = snap.navSettings,
                    hasSavedMap = navMapData != null,
                    savedMap = navMapData
                };
            }
            throw new InvalidDataException("리더보드 항목에 복원 가능한 길찾기 모델 또는 설정이 없습니다.");
        }

        var loaded = LoadRelative<NavigationModel>(entry.fileName);
        if (loaded == null) throw new InvalidDataException("길찾기 저장 파일을 읽을 수 없습니다.");
        if (!loaded.HasTrainedPolicy() && !loaded.HasValidSettings())
            throw new InvalidDataException("저장된 길찾기 항목의 형식이 맞지 않습니다.");
        return loaded;
    }

    public static MotorModel LoadMotorModel(SavedModelEntry entry, MotorTask expectedTask, CharacterKind expectedChar)
    {
        var model = LoadMotorBundle(entry, expectedTask, expectedChar);
        if (!model.Compatible(expectedTask, expectedChar))
            throw new InvalidDataException("저장된 모델이 현재 캐릭터 또는 과제와 호환되지 않습니다.");
        return model;
    }

    public static NavigationModel LoadNavigationModel(SavedModelEntry entry)
    {
        var model = LoadNavigationBundle(entry);
        model.Validate();
        return model;
    }

    static bool IsValidNavPreferences(SimulationView.NavigationPreferences prefs) =>
        prefs != null && prefs.version == 1 && prefs.values != null &&
        prefs.values.Length == SimulationView.NavigationFields.Length &&
        !prefs.values.Any(v => v == null || v.Length > 24) &&
        prefs.drive >= 0 && prefs.drive <= 2 &&
        Enum.IsDefined(typeof(LearningMethod), prefs.learning) &&
        Enum.IsDefined(typeof(SearchMethod), prefs.search) &&
        (prefs.parameters == null || prefs.parameters.Length <= 24000);

    static void SyncLegacyModelFile(SavedModelIndex idx, ModelCategory category, CharacterKind ch)
    {
        if (category == ModelCategory.Navigation)
        {
            var nextNav = idx.entries.FirstOrDefault(e => e != null && e.category == ModelCategory.Navigation && e.hasModel);
            if (nextNav == null)
                DeleteRelative("navigation-model");
            else
            {
                try
                {
                    var remaining = LoadNavigationModel(nextNav);
                    DataFiles.Save("navigation-model", remaining);
                }
                catch { DeleteRelative("navigation-model"); }
            }
        }
        else
        {
            MotorTask t = category == ModelCategory.Walk ? MotorTask.Walk : MotorTask.Jump;
            string legacyName = LegacyMotorFileName(t, ch);
            var nextMotor = idx.entries.FirstOrDefault(e => e != null && e.category == category && e.character == ch && e.hasModel);
            if (nextMotor == null)
                DeleteRelative(legacyName);
            else
            {
                try
                {
                    var remaining = LoadMotorModel(nextMotor, t, ch);
                    DataFiles.Save(legacyName, remaining);
                }
                catch { DeleteRelative(legacyName); }
            }
        }
    }

    public static bool DeleteModelEntry(SavedModelEntry entry)
    {
        if (entry == null) return false;
        if (entry.kind == SavedEntryKind.Leaderboard)
            return DeleteLeaderboardEntry(entry.leaderboardId);
        DeleteRelative(entry.fileName);
        if (!entry.isLegacy)
        {
            var idx = LoadIndex();
            idx.entries.RemoveAll(e => e == null || e.id == entry.id);
            SaveIndex(idx);

            // 실제 학습 모델 항목을 삭제한 경우에만 단일 호환 파일을 동기화/정리한다(설정 전용 프리셋 삭제 시 기존 레거시 모델 보존).
            if (entry.hasModel)
                SyncLegacyModelFile(idx, entry.category, entry.character);
        }
        return true;
    }

    // ==================== 최종 트랙 리더보드 (캐릭터별 최대 5개) ====================

    static LeaderboardFile LoadLeaderboardFile()
    {
        try
        {
            var file = LoadRelative<LeaderboardFile>(LeaderboardFileName);
            if (file != null && file.entries != null) return file;
        }
        catch { }
        return new LeaderboardFile();
    }

    static void SaveLeaderboardFile(LeaderboardFile file) => SaveRelative(LeaderboardFileName, file);

    static string SnapshotFileFor(string id) => Path.Combine("leaderboard", id);

    /// <summary>
    /// 모든 캐릭터의 리더보드 상위 기록(캐릭터당 최대 5개)을 합쳐 반환한다.
    /// 기존 course-leaderboard.json의 단일 목록도 character 필드로 자동 분류된다.
    /// </summary>
    public static List<LeaderboardEntry> ListLeaderboard()
    {
        var file = LoadLeaderboardFile();
        var all = new List<LeaderboardEntry>();
        foreach (CharacterKind ch in Enum.GetValues(typeof(CharacterKind)))
        {
            var group = file.entries.Where(e => e != null && e.character == ch).ToList();
            SortLeaderboard(group);
            all.AddRange(group.Take(MaxLeaderboardEntries));
        }
        SortLeaderboard(all);
        return all;
    }

    /// <summary>
    /// 지정 캐릭터(테크뇽 또는 사람)의 상위 5개 리더보드 기록만 정렬해 반환한다.
    /// </summary>
    public static List<LeaderboardEntry> ListLeaderboard(CharacterKind character)
    {
        var file = LoadLeaderboardFile();
        var group = file.entries.Where(e => e != null && e.character == character).ToList();
        SortLeaderboard(group);
        return group.Take(MaxLeaderboardEntries).ToList();
    }

    static int CompareFiniteAsc(float a, float b)
    {
        bool af = DataFiles.Finite(a), bf = DataFiles.Finite(b);
        if (af != bf) return af ? -1 : 1;
        if (!af) return 0;
        return a.CompareTo(b);
    }

    static void SortLeaderboard(List<LeaderboardEntry> entries)
    {
        entries.Sort((a, b) =>
        {
            int t = CompareFiniteAsc(a.timeSeconds, b.timeSeconds);
            if (t != 0) return t;
            int c = a.collisions.CompareTo(b.collisions);
            if (c != 0) return c;
            int d = CompareFiniteAsc(a.distance, b.distance);
            if (d != 0) return d;
            int s = string.CompareOrdinal(a.savedAt ?? "", b.savedAt ?? "");
            if (s != 0) return s;
            return string.CompareOrdinal(a.id ?? "", b.id ?? "");
        });
    }

    public static bool TryGetEvictedLeaderboardEntry(LeaderboardEntry candidate, out LeaderboardEntry evicted)
    {
        evicted = null;
        if (candidate == null || !DataFiles.Finite(candidate.timeSeconds) || candidate.timeSeconds < 0f ||
            !DataFiles.Finite(candidate.distance) || candidate.distance < 0f)
            return false;

        var file = LoadLeaderboardFile();
        var sameChar = file.entries.Where(e => e != null && e.character == candidate.character).ToList();
        SortLeaderboard(sameChar);
        if (sameChar.Count < MaxLeaderboardEntries) return false;

        const string previewId = "\uffff__candidate_eviction_preview__";
        string previewSavedAt = DateTime.Now.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        sameChar.Add(new LeaderboardEntry
        {
            id = previewId,
            character = candidate.character,
            timeSeconds = candidate.timeSeconds,
            collisions = candidate.collisions,
            distance = candidate.distance,
            savedAt = previewSavedAt
        });
        SortLeaderboard(sameChar);

        int insertedIndex = sameChar.FindIndex(e => e.id == previewId);
        if (insertedIndex >= 0 && insertedIndex < MaxLeaderboardEntries && sameChar.Count > MaxLeaderboardEntries)
        {
            evicted = sameChar[MaxLeaderboardEntries];
            return evicted != null;
        }
        return false;
    }

    public static bool ExportLeaderboardEntryToLibrary(string baseName, LeaderboardEntry entry, out string summary)
    {
        var snapshot = entry != null ? LoadLeaderboardSnapshot(entry.id) : null;
        return ExportLeaderboardEntryToLibrary(baseName, entry, snapshot, out summary);
    }

    public static bool ExportLeaderboardEntryToLibrary(string baseName, LeaderboardEntry entry,
        LeaderboardSnapshot snapshot, out string summary)
    {
        if (entry == null)
        {
            summary = "따로 저장할 리더보드 기록이 없습니다.";
            return false;
        }
        if (snapshot == null && !string.IsNullOrEmpty(entry.id))
            snapshot = LoadLeaderboardSnapshot(entry.id);

        string cleanBase = SanitizeName(string.IsNullOrWhiteSpace(baseName) ? entry.recordName : baseName);
        if (string.IsNullOrEmpty(cleanBase))
        {
            summary = "유효한 저장 이름을 입력하세요. (특수문자 제외)";
            return false;
        }

        try
        {
        var savedItems = new List<string>();
        ContinuousMap courseMap = null;
        if (snapshot != null && snapshot.hasCourseMap && snapshot.courseMap != null)
        {
            try { courseMap = snapshot.courseMap.Restore(); }
            catch { courseMap = null; }
        }
        ContinuousMap navMap = courseMap != null ? RunningCourse.MapWithoutHurdles(courseMap) : null;

        // 1) 걷기 모델·설정 독립 복사 (스냅샷에 없으면 해당 캐릭터 기본 추천 모델로 하위 호환 보완)
        bool hasWalkModel = snapshot != null && snapshot.hasWalkModel && snapshot.walkModel != null &&
                            snapshot.walkModel.Compatible(MotorTask.Walk, entry.character);
        bool hasWalkSettings = snapshot != null && snapshot.hasWalkSettings &&
                               SimulationView.ValidMotorSettings(snapshot.walkSettings);
        MotorModel walkToSave;
        if (hasWalkModel)
        {
            walkToSave = JsonUtility.FromJson<MotorModel>(JsonUtility.ToJson(snapshot.walkModel));
            if (!walkToSave.hasSettings || !SimulationView.ValidMotorSettings(walkToSave.savedSettings))
            {
                walkToSave.hasSettings = true;
                walkToSave.savedSettings = hasWalkSettings
                    ? CloneMotorSettings(snapshot.walkSettings)
                    : MotorSettings.Recommended(MotorTask.Walk, entry.character);
                walkToSave.savedWalkTarget = snapshot.walkTarget.sqrMagnitude > .01f
                    ? snapshot.walkTarget : new Vector2(5f, 8f);
                walkToSave.savedShowAllEpisodes = snapshot.walkShowAllEpisodes;
            }
        }
        else
        {
            walkToSave = MotorModel.CreatePreparedSnapshot(MotorTask.Walk, entry.character);
            if (hasWalkSettings)
            {
                walkToSave.savedSettings = CloneMotorSettings(snapshot.walkSettings);
                if (snapshot.walkTarget.sqrMagnitude > .01f)
                    walkToSave.savedWalkTarget = snapshot.walkTarget;
                walkToSave.savedShowAllEpisodes = snapshot.walkShowAllEpisodes;
            }
        }
        SaveMotorModel(cleanBase, MotorTask.Walk, entry.character, walkToSave, overwrite: false, out _, SavedEntryKind.TrainedModel);
        savedItems.Add("걷기 모델");

        // 2) 점프 모델·설정 독립 복사 (스냅샷에 없으면 해당 캐릭터 기본 추천 모델로 하위 호환 보완)
        bool hasJumpModel = snapshot != null && snapshot.hasJumpModel && snapshot.jumpModel != null &&
                            snapshot.jumpModel.Compatible(MotorTask.Jump, entry.character);
        bool hasJumpSettings = snapshot != null && snapshot.hasJumpSettings &&
                               SimulationView.ValidMotorSettings(snapshot.jumpSettings);
        MotorModel jumpToSave;
        if (hasJumpModel)
        {
            jumpToSave = JsonUtility.FromJson<MotorModel>(JsonUtility.ToJson(snapshot.jumpModel));
            if (!jumpToSave.hasSettings || !SimulationView.ValidMotorSettings(jumpToSave.savedSettings))
            {
                jumpToSave.hasSettings = true;
                jumpToSave.savedSettings = hasJumpSettings
                    ? CloneMotorSettings(snapshot.jumpSettings)
                    : MotorSettings.Recommended(MotorTask.Jump, entry.character);
                jumpToSave.savedShowAllEpisodes = snapshot.jumpShowAllEpisodes;
            }
        }
        else
        {
            jumpToSave = MotorModel.CreatePreparedSnapshot(MotorTask.Jump, entry.character);
            if (hasJumpSettings)
            {
                jumpToSave.savedSettings = CloneMotorSettings(snapshot.jumpSettings);
                jumpToSave.savedShowAllEpisodes = snapshot.jumpShowAllEpisodes;
            }
        }
        SaveMotorModel(cleanBase, MotorTask.Jump, entry.character, jumpToSave, overwrite: false, out _, SavedEntryKind.TrainedModel);
        savedItems.Add("점프 모델");

        // 3) 길찾기 AI 모델 또는 설정 독립 복사
        bool hasNavModel = snapshot != null && snapshot.hasNavModel && snapshot.navModel != null && snapshot.navModel.HasTrainedPolicy();
        bool hasNavSettings = snapshot != null && snapshot.hasNavSettings && IsValidNavPreferences(snapshot.navSettings);
        if (hasNavModel)
        {
            var navCopy = JsonUtility.FromJson<NavigationModel>(JsonUtility.ToJson(snapshot.navModel));
            if ((!navCopy.hasSettings || !navCopy.HasValidSettings()) && hasNavSettings)
            {
                navCopy.hasSettings = true;
                navCopy.savedSettings = JsonUtility.FromJson<SimulationView.NavigationPreferences>(
                    JsonUtility.ToJson(snapshot.navSettings));
            }
            if (!navCopy.hasSavedMap && navMap != null)
            {
                navCopy.hasSavedMap = true;
                navCopy.savedMap = MapData.Capture(navMap);
            }
            SaveNavigationModel(cleanBase, navCopy, navMap, overwrite: false, out _, SavedEntryKind.TrainedModel);
            savedItems.Add("길찾기 모델");
        }
        else if (entry.navMode == CourseNavMode.LearnedAi && hasNavSettings)
        {
            var prefsCopy = JsonUtility.FromJson<SimulationView.NavigationPreferences>(
                JsonUtility.ToJson(snapshot.navSettings));
            SaveNavigationSettingsEntry(cleanBase, prefsCopy, null, navMap, overwrite: false, out _);
            savedItems.Add("길찾기 설정");
        }

        // 4) 코스 맵 독립 복사
        if (courseMap != null)
        {
            SaveMapEntry(cleanBase, MapOriginKind.Course, courseMap, overwrite: false, out _);
            savedItems.Add("코스 맵");
        }

        summary = $"'{cleanBase}' 이름으로 {string.Join(" · ", savedItems)}을 내 저장소에 저장했습니다.";
        return true;
        }
        catch (Exception ex)
        {
            summary = "내 저장소 저장 실패: " + ex.Message;
            return false;
        }
    }

    public static bool SaveLeaderboardEntry(string rawName, LeaderboardEntry entry, LeaderboardSnapshot snapshot,
        out int rank, out string message)
    {
        if (entry == null || !DataFiles.Finite(entry.timeSeconds) || entry.timeSeconds < 0f ||
            !DataFiles.Finite(entry.distance) || entry.distance < 0f)
        {
            rank = -1;
            message = "저장할 완주 기록이 유효하지 않습니다.";
            return false;
        }

        string name = SanitizeName(rawName);
        if (string.IsNullOrEmpty(name))
        {
            rank = -1;
            message = "기록 이름을 입력하세요.";
            return false;
        }

        string charName = CharacterName(entry.character);
        entry.id = $"lb_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        entry.recordName = name;
        entry.savedAt = DateTime.Now.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

        var file = LoadLeaderboardFile();
        var sameChar = file.entries.Where(e => e != null && e.character == entry.character).ToList();
        var otherChars = file.entries.Where(e => e != null && e.character != entry.character).ToList();

        sameChar.Add(entry);
        SortLeaderboard(sameChar);

        // 동일 캐릭터의 기존 기록끼리만 비교해 상위 5위 진입 여부를 판정한다.
        int insertedIndex = sameChar.FindIndex(e => e.id == entry.id);
        if (insertedIndex < 0 || insertedIndex >= MaxLeaderboardEntries)
        {
            rank = -1;
            message = $"현재 {charName} 상위 {MaxLeaderboardEntries}위 기록보다 느려 등록되지 않았습니다.";
            return false;
        }

        if (snapshot != null)
            SaveRelative(SnapshotFileFor(entry.id), snapshot);

        var droppedIds = new List<string>();
        while (sameChar.Count > MaxLeaderboardEntries)
        {
            var dropped = sameChar[sameChar.Count - 1];
            sameChar.RemoveAt(sameChar.Count - 1);
            droppedIds.Add(dropped.id);
        }

        // 다른 캐릭터의 기록은 그대로 보존하고, 현재 캐릭터의 정렬된 상위 5개와 합쳐 먼저 인덱스를 커밋한 뒤 밀려난 스냅샷을 정리한다.
        var combined = new List<LeaderboardEntry>(otherChars.Count + sameChar.Count);
        combined.AddRange(otherChars);
        combined.AddRange(sameChar);
        file.entries = combined;
        try
        {
            SaveLeaderboardFile(file);
        }
        catch
        {
            if (snapshot != null) DeleteRelative(SnapshotFileFor(entry.id));
            throw;
        }
        foreach (string droppedId in droppedIds)
            DeleteRelative(SnapshotFileFor(droppedId));

        rank = insertedIndex + 1;
        message = $"{charName} 리더보드 {rank}위로 저장되었습니다. ({name})";
        return true;
    }

    public static LeaderboardSnapshot LoadLeaderboardSnapshot(string entryId)
    {
        if (string.IsNullOrEmpty(entryId)) return null;
        try { return LoadRelative<LeaderboardSnapshot>(SnapshotFileFor(entryId)); }
        catch { return null; }
    }

    public static bool DeleteLeaderboardEntry(string entryId)
    {
        if (string.IsNullOrEmpty(entryId)) return false;
        var file = LoadLeaderboardFile();
        int removed = file.entries.RemoveAll(e => e == null || e.id == entryId);
        if (removed > 0)
        {
            SaveLeaderboardFile(file);
            DeleteRelative(SnapshotFileFor(entryId));
            return true;
        }
        return false;
    }

    // ==================== 항목별 개별 저장 데이터 조회 · 초기화 ====================

    static List<string> FindMatchingRootFiles(params string[] patterns)
    {
        var results = new List<string>();
        if (!Directory.Exists(RootFolder)) return results;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string pattern in patterns)
        {
            try
            {
                foreach (string file in Directory.GetFiles(RootFolder, pattern, SearchOption.TopDirectoryOnly))
                {
                    string normalized = Path.GetFullPath(file);
                    if (seen.Add(normalized)) results.Add(normalized);
                }
            }
            catch { }
        }
        return results;
    }

    static bool DeleteFilePath(string fullPath)
    {
        if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath)) return false;
        File.Delete(fullPath);
        return true;
    }

    public static int CountSavedData(ResetDataCategory category)
    {
        switch (category)
        {
            case ResetDataCategory.LeaderboardTechnyong:
                return ListLeaderboard(CharacterKind.Technyong).Count;
            case ResetDataCategory.LeaderboardHuman:
                return ListLeaderboard(CharacterKind.Human).Count;
            case ResetDataCategory.Walk:
                return CountMotorCategoryData(MotorTask.Walk);
            case ResetDataCategory.Jump:
                return CountMotorCategoryData(MotorTask.Jump);
            case ResetDataCategory.Navigation:
                return CountNavigationCategoryData();
            case ResetDataCategory.Maps:
                return CountSavedMapsData();
            default:
                return 0;
        }
    }

    public static int CountSavedMotorData(MotorTask task, CharacterKind character) =>
        CountMotorCategoryData(task, character);

    static int CountMotorCategoryData(MotorTask task, CharacterKind? character = null)
    {
        var category = task == MotorTask.Walk ? ModelCategory.Walk : ModelCategory.Jump;
        var idx = LoadIndex();
        int count = 0;
        bool hasTechModel = false, hasHumanModel = false;
        foreach (var e in idx.entries)
        {
            if (e == null || e.category != category) continue;
            if (character.HasValue && e.character != character.Value) continue;
            if (!RelativeFileExists(e.fileName)) continue;
            count++;
            if (e.hasModel)
            {
                if (e.character == CharacterKind.Human) hasHumanModel = true;
                else hasTechModel = true;
            }
        }

        // 통합 인덱스에 없는 단독 레거시 모델 파일(walk-model-* / jump-model-*) 카운트
        if ((!character.HasValue || character.Value == CharacterKind.Technyong) &&
            !hasTechModel && File.Exists(SafeRelativePath(LegacyMotorFileName(task, CharacterKind.Technyong)))) count++;
        if ((!character.HasValue || character.Value == CharacterKind.Human) &&
            !hasHumanModel && File.Exists(SafeRelativePath(LegacyMotorFileName(task, CharacterKind.Human)))) count++;

        // 레거시 설정 파일(settings-Walk-*.json / settings-Jump-*.json) 카운트
        string taskToken = task == MotorTask.Walk ? "Walk" : "Jump";
        if (character.HasValue)
        {
            string charToken = character.Value == CharacterKind.Human ? "Human" : "Technyong";
            string charLower = charToken.ToLowerInvariant();
            count += FindMatchingRootFiles(
                $"settings-{taskToken}-{charToken}.json",
                $"settings-{taskToken}-{charLower}.json",
                $"settings-{taskToken.ToLowerInvariant()}-{charToken}.json",
                $"settings-{taskToken.ToLowerInvariant()}-{charLower}.json").Count;
        }
        else
        {
            count += FindMatchingRootFiles($"settings-{taskToken}-*.json", $"settings-{taskToken.ToLowerInvariant()}-*.json").Count;
        }
        return count;
    }

    static int CountNavigationCategoryData()
    {
        var idx = LoadIndex();
        int count = 0;
        bool hasNavModel = false;
        foreach (var e in idx.entries)
        {
            if (e == null || e.category != ModelCategory.Navigation) continue;
            if (!RelativeFileExists(e.fileName)) continue;
            count++;
            if (e.hasModel) hasNavModel = true;
        }

        if (!hasNavModel && File.Exists(SafeRelativePath("navigation-model"))) count++;
        if (File.Exists(SafeRelativePath("dqn-model"))) count++;
        if (File.Exists(SafeRelativePath("settings-navigation"))) count++;
        return count;
    }

    /// <summary>
    /// 지정 캐릭터(테크뇽 또는 사람)의 리더보드 항목과 연결된 스냅샷 파일만 전체 삭제한다.
    /// </summary>
    public static int ClearLeaderboard(CharacterKind character)
    {
        var file = LoadLeaderboardFile();
        var targets = file.entries.Where(e => e != null && e.character == character).ToList();
        if (targets.Count == 0) return 0;

        file.entries.RemoveAll(e => e == null || e.character == character);
        SaveLeaderboardFile(file);

        foreach (var entry in targets)
            DeleteRelative(SnapshotFileFor(entry.id));

        // 인덱스 밖의 고아 리더보드 스냅샷 파일 정리
        string lbDir = Path.Combine(RootFolder, "leaderboard");
        if (Directory.Exists(lbDir))
        {
            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in file.entries)
            {
                if (e != null && !string.IsNullOrEmpty(e.id) &&
                    TrySafeRelativePath(SnapshotFileFor(e.id), out string snapPath))
                    referenced.Add(snapPath);
            }
            foreach (string path in Directory.GetFiles(lbDir, "*.json", SearchOption.TopDirectoryOnly))
            {
                string full = Path.GetFullPath(path);
                if (!referenced.Contains(full)) DeleteFilePath(full);
            }
        }
        return targets.Count;
    }

    /// <summary>
    /// 걷기 또는 점프 카테고리의 통합 저장 항목(모델·설정)과 레거시 파일을 삭제한다.
    /// character가 지정되면 해당 캐릭터 항목만 정리하고, null이면 전체 캐릭터를 정리한다.
    /// </summary>
    public static int ClearMotorCategory(MotorTask task, CharacterKind? character = null)
    {
        var category = task == MotorTask.Walk ? ModelCategory.Walk : ModelCategory.Jump;
        var idx = LoadIndex();
        int removed = 0;
        bool hasTechModel = false, hasHumanModel = false;

        for (int i = idx.entries.Count - 1; i >= 0; i--)
        {
            var e = idx.entries[i];
            if (e == null || e.category != category) continue;
            if (character.HasValue && e.character != character.Value) continue;
            bool existed = RelativeFileExists(e.fileName);
            if (existed && e.hasModel)
            {
                if (e.character == CharacterKind.Human) hasHumanModel = true;
                else hasTechModel = true;
            }
            DeleteRelative(e.fileName);
            idx.entries.RemoveAt(i);
            if (existed) removed++;
        }
        SaveIndex(idx);

        // 전체 캐릭터 정리 시 models/ 폴더의 해당 과제 고아 파일도 정리
        if (!character.HasValue)
        {
            string modelsDir = Path.Combine(RootFolder, "models");
            if (Directory.Exists(modelsDir))
            {
                string pattern = task == MotorTask.Walk ? "walk_*.json" : "jump_*.json";
                foreach (string path in Directory.GetFiles(modelsDir, pattern, SearchOption.TopDirectoryOnly))
                    DeleteFilePath(path);
            }
        }

        // 레거시 모델 파일 및 설정 파일 정리
        string prefix = task == MotorTask.Walk ? "walk-model-" : "jump-model-";
        string taskToken = task == MotorTask.Walk ? "Walk" : "Jump";
        string techLegacy = SafeRelativePath(LegacyMotorFileName(task, CharacterKind.Technyong));
        string humanLegacy = SafeRelativePath(LegacyMotorFileName(task, CharacterKind.Human));

        List<string> legacyTargets;
        if (character.HasValue)
        {
            string charToken = character.Value == CharacterKind.Human ? "Human" : "Technyong";
            string charLower = charToken.ToLowerInvariant();
            legacyTargets = FindMatchingRootFiles(
                $"{prefix}{charLower}.json",
                $"settings-{taskToken}-{charToken}.json",
                $"settings-{taskToken}-{charLower}.json",
                $"settings-{taskToken.ToLowerInvariant()}-{charToken}.json",
                $"settings-{taskToken.ToLowerInvariant()}-{charLower}.json");
        }
        else
        {
            legacyTargets = FindMatchingRootFiles(
                $"{prefix}*.json",
                $"settings-{taskToken}-*.json",
                $"settings-{taskToken.ToLowerInvariant()}-*.json");
        }

        foreach (string path in legacyTargets)
        {
            bool isMirroredTech = hasTechModel && string.Equals(path, techLegacy, StringComparison.OrdinalIgnoreCase);
            bool isMirroredHuman = hasHumanModel && string.Equals(path, humanLegacy, StringComparison.OrdinalIgnoreCase);
            if (DeleteFilePath(path) && !isMirroredTech && !isMirroredHuman)
                removed++;
        }

        return removed;
    }

    /// <summary>
    /// 길찾기 카테고리의 통합 저장 항목(AI 모델·설정)과 레거시 파일(navigation-model, dqn-model, settings-navigation)을 모두 삭제한다.
    /// </summary>
    public static int ClearNavigationCategory()
    {
        var idx = LoadIndex();
        int removed = 0;
        bool hasNavModel = false;

        for (int i = idx.entries.Count - 1; i >= 0; i--)
        {
            var e = idx.entries[i];
            if (e == null || e.category != ModelCategory.Navigation) continue;
            bool existed = RelativeFileExists(e.fileName);
            if (existed && e.hasModel) hasNavModel = true;
            DeleteRelative(e.fileName);
            idx.entries.RemoveAt(i);
            if (existed) removed++;
        }
        SaveIndex(idx);

        string modelsDir = Path.Combine(RootFolder, "models");
        if (Directory.Exists(modelsDir))
        {
            foreach (string path in Directory.GetFiles(modelsDir, "nav_*.json", SearchOption.TopDirectoryOnly))
                DeleteFilePath(path);
        }

        if (DeleteFilePath(SafeRelativePath("navigation-model")) && !hasNavModel) removed++;
        if (DeleteFilePath(SafeRelativePath("dqn-model"))) removed++;
        if (DeleteFilePath(SafeRelativePath("settings-navigation"))) removed++;
        return removed;
    }

    // ==================== 이름 기반 다중 맵 저장 · 목록 · 불러오기 · 삭제 · 초기화 ====================

    static SavedMapIndex LoadMapIndex()
    {
        try
        {
            var idx = LoadRelative<SavedMapIndex>(MapIndexFile);
            if (idx != null && idx.entries != null) return idx;
        }
        catch { }
        return new SavedMapIndex();
    }

    static void SaveMapIndex(SavedMapIndex idx) => SaveRelative(MapIndexFile, idx);
    static void TrySaveMapIndex(SavedMapIndex idx) { try { SaveMapIndex(idx); } catch { } }

    static string LegacyMapFileName(MapOriginKind origin) => origin == MapOriginKind.Course ? "course-map" : "map";

    public static string SuggestMapName(MapOriginKind origin, ContinuousMap map)
    {
        string originTag = origin == MapOriginKind.Course ? "코스" : "길찾기";
        string mapTag = DescribeCourseName(map, shortTag: true);
        string prefix = $"{originTag}_{mapTag}";
        var existing = new HashSet<string>(ListSavedMaps().Select(e => e.name), StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 999; i++)
        {
            string candidate = $"{prefix}_{i:00}";
            if (!existing.Contains(candidate)) return candidate;
        }
        return $"{prefix}_{DateTime.Now:HHmmss}";
    }

    public static bool MapNameExists(string rawName)
    {
        string name = SanitizeName(rawName);
        if (string.IsNullOrEmpty(name)) return false;
        var idx = LoadMapIndex();
        return idx.entries.Any(e => e != null && string.Equals(e.name, name, StringComparison.OrdinalIgnoreCase));
    }

    public static SavedMapEntry SaveMapEntry(string rawName, MapOriginKind origin, ContinuousMap map,
        bool overwrite, out string finalName)
    {
        if (map == null) throw new InvalidOperationException("저장할 맵 데이터가 없습니다.");
        string name = SanitizeName(rawName);
        if (string.IsNullOrEmpty(name)) throw new InvalidOperationException("저장할 맵 이름을 입력하세요.");

        var idx = LoadMapIndex();
        var dup = idx.entries.FirstOrDefault(e => e != null && string.Equals(e.name, name, StringComparison.OrdinalIgnoreCase));
        if (dup != null && !overwrite)
        {
            name = MakeUniqueName(name, idx.entries.Where(e => e != null).Select(e => e.name));
            dup = null;
        }

        int hurdles = 0;
        foreach (var o in map.Obstacles)
            if (o.Kind == ObstacleKind.Hurdle) hurdles++;

        string id = dup != null ? dup.id : $"map_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        string fileName = dup != null ? dup.fileName : Path.Combine("maps", id);
        string now = DateTime.Now.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

        bool originChanged = dup != null && dup.origin != origin;
        MapOriginKind oldOrigin = dup != null ? dup.origin : origin;
        var data = MapData.Capture(map);
        SaveRelative(fileName, data);
        // 기존 단일 파일(map.json / course-map.json) 하위 호환 유지
        DataFiles.Save(LegacyMapFileName(origin), data);

        if (dup != null)
        {
            dup.origin = origin;
            dup.width = map.Width;
            dup.depth = map.Depth;
            dup.obstacleCount = map.Obstacles.Count;
            dup.hurdleCount = hurdles;
            dup.savedAt = now;
            idx.entries.Remove(dup);
            idx.entries.Insert(0, dup);
            SaveMapIndex(idx);
            if (originChanged)
            {
                var remainingOld = idx.entries.FirstOrDefault(e => e != null && e.origin == oldOrigin);
                if (remainingOld == null)
                    DeleteRelative(LegacyMapFileName(oldOrigin));
                else
                {
                    try { DataFiles.Save(LegacyMapFileName(oldOrigin), MapData.Capture(LoadSavedMap(remainingOld))); }
                    catch { DeleteRelative(LegacyMapFileName(oldOrigin)); }
                }
            }
            finalName = dup.name;
            return dup;
        }

        var entry = new SavedMapEntry
        {
            id = id,
            name = name,
            origin = origin,
            width = map.Width,
            depth = map.Depth,
            obstacleCount = map.Obstacles.Count,
            hurdleCount = hurdles,
            fileName = fileName,
            savedAt = now,
            isLegacy = false
        };
        idx.entries.Insert(0, entry);
        SaveMapIndex(idx);
        finalName = name;
        return entry;
    }

    public static bool TryLoadLeaderboardMap(string entryId, out ContinuousMap map)
    {
        map = null;
        var snap = LoadLeaderboardSnapshot(entryId);
        if (snap == null || !snap.hasCourseMap || snap.courseMap == null) return false;
        try
        {
            map = snap.courseMap.Restore();
            return map != null;
        }
        catch
        {
            map = null;
            return false;
        }
    }

    public static List<SavedMapEntry> ListSavedMaps(bool includeLeaderboard = false)
    {
        var idx = LoadMapIndex();
        var list = new List<SavedMapEntry>();
        bool dirty = false;

        for (int i = idx.entries.Count - 1; i >= 0; i--)
        {
            var e = idx.entries[i];
            if (e == null || !RelativeFileExists(e.fileName))
            {
                idx.entries.RemoveAt(i);
                dirty = true;
            }
        }
        if (dirty) TrySaveMapIndex(idx);

        bool hasNav = false, hasCourse = false;
        foreach (var e in idx.entries)
        {
            list.Add(e);
            if (e.origin == MapOriginKind.Course) hasCourse = true;
            else hasNav = true;
        }

        if (!hasNav) TryAppendLegacyMap(list, MapOriginKind.Navigation);
        if (!hasCourse) TryAppendLegacyMap(list, MapOriginKind.Course);

        if (includeLeaderboard)
        {
            foreach (var lb in ListLeaderboard())
            {
                if (!TryLoadLeaderboardMap(lb.id, out var lbMap)) continue;
                int hurdles = 0;
                foreach (var o in lbMap.Obstacles)
                    if (o.Kind == ObstacleKind.Hurdle) hurdles++;
                list.Add(new SavedMapEntry
                {
                    id = "lb_map_" + lb.id,
                    name = lb.recordName,
                    origin = MapOriginKind.Leaderboard,
                    leaderboardCharacter = lb.character,
                    leaderboardId = lb.id,
                    width = lbMap.Width,
                    depth = lbMap.Depth,
                    obstacleCount = lbMap.Obstacles.Count,
                    hurdleCount = hurdles,
                    savedAt = lb.savedAt,
                    isLegacy = false
                });
            }

            // 길찾기 AI 저장 항목에 함께 보관된 맵도 통합 목록에 포함 (삭제 보호)
            var modelIdx = LoadIndex();
            foreach (var m in modelIdx.entries)
            {
                if (m == null || m.category != ModelCategory.Navigation) continue;
                if (!RelativeFileExists(m.fileName)) continue;
                try
                {
                    var navBundle = LoadRelative<NavigationModel>(m.fileName);
                    if (navBundle == null || !navBundle.TryRestoreSavedMap(out var navMap)) continue;
                    int hurdles = 0;
                    foreach (var o in navMap.Obstacles)
                        if (o.Kind == ObstacleKind.Hurdle) hurdles++;
                    list.Add(new SavedMapEntry
                    {
                        id = "nav_map_" + m.id,
                        name = m.name,
                        origin = MapOriginKind.NavigationModel,
                        sourceModelFileName = m.fileName,
                        width = navMap.Width,
                        depth = navMap.Depth,
                        obstacleCount = navMap.Obstacles.Count,
                        hurdleCount = hurdles,
                        savedAt = m.savedAt,
                        isLegacy = false
                    });
                }
                catch { }
            }
        }
        return list;
    }

    static void TryAppendLegacyMap(List<SavedMapEntry> list, MapOriginKind origin)
    {
        string legacyFile = LegacyMapFileName(origin);
        if (!File.Exists(SafeRelativePath(legacyFile))) return;
        try
        {
            var data = LoadRelative<MapData>(legacyFile);
            if (data == null) return;
            var map = data.Restore();
            int hurdles = 0;
            foreach (var o in map.Obstacles)
                if (o.Kind == ObstacleKind.Hurdle) hurdles++;
            list.Add(new SavedMapEntry
            {
                id = "legacy_" + legacyFile,
                name = origin == MapOriginKind.Course ? "기본 저장 코스 맵" : "기본 저장 길찾기 맵",
                origin = origin,
                width = map.Width,
                depth = map.Depth,
                obstacleCount = map.Obstacles.Count,
                hurdleCount = hurdles,
                fileName = legacyFile,
                savedAt = "",
                isLegacy = true
            });
        }
        catch { }
    }

    public static ContinuousMap LoadSavedMap(SavedMapEntry entry)
    {
        if (entry == null) throw new InvalidDataException("선택된 맵이 없습니다.");
        if (entry.IsLeaderboard)
        {
            if (TryLoadLeaderboardMap(entry.leaderboardId, out var lbMap)) return lbMap;
            throw new InvalidDataException("해당 리더보드 기록에는 저장된 코스 맵이 없습니다.");
        }
        if (entry.IsNavigationModelMap)
        {
            var navBundle = LoadRelative<NavigationModel>(entry.sourceModelFileName);
            if (navBundle != null && navBundle.TryRestoreSavedMap(out var navMap)) return navMap;
            throw new InvalidDataException("해당 길찾기 저장 항목에는 복원 가능한 맵이 없습니다.");
        }
        var data = LoadRelative<MapData>(entry.fileName);
        if (data == null) throw new InvalidDataException("저장된 맵 파일을 읽을 수 없습니다.");
        return data.Restore();
    }

    public static bool DeleteSavedMapEntry(SavedMapEntry entry)
    {
        if (entry == null || entry.IsReadOnlySource) return false;
        DeleteRelative(entry.fileName);
        if (!entry.isLegacy)
        {
            var idx = LoadMapIndex();
            idx.entries.RemoveAll(e => e == null || e.id == entry.id);
            SaveMapIndex(idx);

            // 동일 출처의 남은 최신 맵이 있으면 레거시 파일 동기화, 없으면 함께 정리
            string legacyName = LegacyMapFileName(entry.origin);
            var nextSame = idx.entries.FirstOrDefault(e => e != null && e.origin == entry.origin);
            if (nextSame == null)
            {
                DeleteRelative(legacyName);
            }
            else
            {
                try
                {
                    var remaining = LoadSavedMap(nextSame);
                    DataFiles.Save(legacyName, MapData.Capture(remaining));
                }
                catch { DeleteRelative(legacyName); }
            }
        }
        return true;
    }

    static int CountSavedMapsData() => ListSavedMaps().Count;

    /// <summary>
    /// 저장된 맵 목록(map-library.json, maps/*.json)과 레거시 맵 파일(map.json, course-map.json)을 모두 삭제한다.
    /// </summary>
    public static int ClearMapsCategory()
    {
        var idx = LoadMapIndex();
        int removed = 0;
        bool hasNav = false, hasCourse = false;

        for (int i = idx.entries.Count - 1; i >= 0; i--)
        {
            var e = idx.entries[i];
            if (e == null) { idx.entries.RemoveAt(i); continue; }
            bool existed = RelativeFileExists(e.fileName);
            if (existed)
            {
                if (e.origin == MapOriginKind.Course) hasCourse = true;
                else hasNav = true;
            }
            DeleteRelative(e.fileName);
            idx.entries.RemoveAt(i);
            if (existed) removed++;
        }
        SaveMapIndex(idx);

        // maps/ 폴더 내 혹시 남은 고아 파일 정리
        string mapsDir = Path.Combine(RootFolder, "maps");
        if (Directory.Exists(mapsDir))
        {
            foreach (string path in Directory.GetFiles(mapsDir, "*.json", SearchOption.TopDirectoryOnly))
                DeleteFilePath(path);
        }

        if (DeleteFilePath(SafeRelativePath("map")) && !hasNav) removed++;
        if (DeleteFilePath(SafeRelativePath("course-map")) && !hasCourse) removed++;
        return removed;
    }

    public static int ClearCategory(ResetDataCategory category)
    {
        switch (category)
        {
            case ResetDataCategory.LeaderboardTechnyong: return ClearLeaderboard(CharacterKind.Technyong);
            case ResetDataCategory.LeaderboardHuman: return ClearLeaderboard(CharacterKind.Human);
            case ResetDataCategory.Walk: return ClearMotorCategory(MotorTask.Walk);
            case ResetDataCategory.Jump: return ClearMotorCategory(MotorTask.Jump);
            case ResetDataCategory.Navigation: return ClearNavigationCategory();
            case ResetDataCategory.Maps: return ClearMapsCategory();
            default: return 0;
        }
    }
}
