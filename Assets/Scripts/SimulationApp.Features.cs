using System;
using System.IO;
using UnityEngine;

public sealed partial class SimulationApp
{
    MotorSimulation motor;
    NavigationModel latestNavigation;
    string selectedNavigationModelName;
    ContinuousMap latestTrainedNavMap;
    int latestTrainedNavVersion;

    public bool HasUnsavedNavigationModel =>
        view != null && view.UsesLearning && !navDemoOnly && ready && !loaded && policy != null && !navModelSaved;
    public ContinuousMap CurrentNavigationMap => MapData.Capture(Map).Restore();
    public ContinuousMap LatestTrainedNavigationMap =>
        latestTrainedNavMap != null ? MapData.Capture(latestTrainedNavMap).Restore() : null;
    public int LatestTrainedNavigationVersion => latestTrainedNavVersion;
    public string SelectedNavigationModelLabel
    {
        get
        {
            if (!string.IsNullOrEmpty(selectedNavigationModelName)) return selectedNavigationModelName;
            if (latestNavigation != null)
            {
                int m = (int)latestNavigation.method;
                string mName = m >= 0 && m < SimulationView.LearningNames.Length ? SimulationView.LearningNames[m] : "AI";
                return $"최근 학습 ({mName})";
            }
            var saved = ModelLibrary.ListNavigationModels();
            return saved.Count > 0 ? saved[0].name : "없음";
        }
    }

    public void OnSavedNavigationModelDeleted(string deletedName)
    {
        if (string.Equals(selectedNavigationModelName, deletedName, StringComparison.OrdinalIgnoreCase))
        {
            selectedNavigationModelName = null;
            latestNavigation = null;
        }
    }

    public int ResetSavedNavigationCategory()
    {
        int removed = ModelLibrary.ClearNavigationCategory();
        latestNavigation = null;
        selectedNavigationModelName = null;
        latestTrainedNavMap = null;
        navModelSaved = false;
        view?.RefreshSelectedModelLabels();
        return removed;
    }

    public int ClearSavedDataCategory(ResetDataCategory category, out string statusMessage)
    {
        int removed;
        switch (category)
        {
            case ResetDataCategory.LeaderboardTechnyong:
                removed = motor != null ? motor.ResetLeaderboardCategory(CharacterKind.Technyong) : ModelLibrary.ClearLeaderboard(CharacterKind.Technyong);
                statusMessage = removed > 0
                    ? $"테크뇽 리더보드 기록 {removed}개를 초기화했습니다."
                    : "테크뇽 리더보드에 초기화할 기록이 없습니다.";
                break;
            case ResetDataCategory.LeaderboardHuman:
                removed = motor != null ? motor.ResetLeaderboardCategory(CharacterKind.Human) : ModelLibrary.ClearLeaderboard(CharacterKind.Human);
                statusMessage = removed > 0
                    ? $"사람 리더보드 기록 {removed}개를 초기화했습니다."
                    : "사람 리더보드에 초기화할 기록이 없습니다.";
                break;
            case ResetDataCategory.Walk:
                removed = motor != null ? motor.ResetSavedMotorCategory(MotorTask.Walk) : ModelLibrary.ClearMotorCategory(MotorTask.Walk);
                statusMessage = removed > 0
                    ? $"걷기 저장 데이터 {removed}개를 초기화했습니다."
                    : "초기화할 걷기 저장 데이터가 없습니다.";
                break;
            case ResetDataCategory.Jump:
                removed = motor != null ? motor.ResetSavedMotorCategory(MotorTask.Jump) : ModelLibrary.ClearMotorCategory(MotorTask.Jump);
                statusMessage = removed > 0
                    ? $"점프 저장 데이터 {removed}개를 초기화했습니다."
                    : "초기화할 점프 저장 데이터가 없습니다.";
                break;
            case ResetDataCategory.Navigation:
                removed = ResetSavedNavigationCategory();
                statusMessage = removed > 0
                    ? $"길찾기 저장 데이터 {removed}개를 초기화했습니다."
                    : "초기화할 길찾기 저장 데이터가 없습니다.";
                break;
            case ResetDataCategory.Maps:
                removed = ModelLibrary.ClearMapsCategory();
                statusMessage = removed > 0
                    ? $"저장된 맵 {removed}개를 모두 초기화했습니다."
                    : "초기화할 저장된 맵이 없습니다.";
                break;
            default:
                removed = 0;
                statusMessage = "알 수 없는 초기화 항목입니다.";
                break;
        }

        view?.RefreshLeaderboardWindow();
        view?.RefreshSelectedModelLabels();
        view?.RefreshDataResetModal();
        return removed;
    }

    public int ClearSavedMotorForCharacter(MotorTask kind, CharacterKind character, out string statusMessage)
    {
        int removed = motor != null
            ? motor.ResetSavedMotorCategory(kind, character)
            : ModelLibrary.ClearMotorCategory(kind, character);
        string charName = character == CharacterKind.Human ? "사람" : "테크뇽";
        string taskName = kind == MotorTask.Walk ? "걷기" : "점프";
        statusMessage = removed > 0
            ? $"{charName} {taskName} 저장 데이터 {removed}개를 초기화했습니다."
            : $"초기화할 {charName} {taskName} 저장 데이터가 없습니다.";
        view?.RefreshLeaderboardWindow();
        view?.RefreshSelectedModelLabels();
        view?.RefreshDataResetModal();
        return removed;
    }

    public void OpenHome() => ReturnToHub(0);
    public void OpenCharacterSelect() => ReturnToHub(1);
    public void OpenMenu() => ReturnToHub(2);

    public void ChooseCharacterAndOpenMenu(CharacterKind kind)
    {
        SetCharacterKind(kind);
        ReturnToHub(2);
    }

    public void SetCharacterKind(CharacterKind kind)
    {
        bool changed = CurrentCharacter != kind;
        CurrentCharacter = kind;
        if (changed)
        {
            // 길찾기 물리 걷기가 실행 중이거나 완료 상태로 열려 있었다면 안전하게 닫고 길찾기 월드를 복원한다.
            if (motor != null && motor.Active && motor.IsExternalNavigation)
            {
                if (running != null) StopInternal(rememberModel: false);
                motor.Close();
                if (cameraEnabled && world != null) world.gameObject.SetActive(true);
            }
            else if (running != null && motor != null && motor.Active)
            {
                StopInternal(rememberModel: false);
            }
            world?.SetCharacterKind(kind);
            if (motor != null && motor.Active && !motor.IsExternalNavigation)
                motor.ApplyCharacterKind(kind);
        }
        view?.RefreshCharacterBadge(kind);
        view?.RefreshSelectedModelLabels();
    }

    public void SyncCameraViewport(Rect viewport)
    {
        world?.CameraControl?.SetViewport(viewport);
        motor?.SetViewport(viewport);
    }

    void ReturnToHub(int hubIndex)
    {
        StopInternal(rememberModel: false);
        motor.Close();
        editing = cameraEnabled = false;
        world.gameObject.SetActive(false);
        view.ShowHubScreen(hubIndex);
    }

    public void OpenNavigation()
    {
        Stop();
        motor.Close();
        world.gameObject.SetActive(true);
        RepaintMap();
        view.ShowSettings();
        OpenSettings();
    }

    public void OpenMotor(MotorTask task, bool course = false)
    {
        Stop();
        editing = cameraEnabled = false;
        world.gameObject.SetActive(false);
        motor.Open(task, course);
    }

    public void ToggleCamera()
    {
        if (motor.Active) motor.ToggleCamera();
        else world.CameraControl.ToggleTop();
    }

    public void ResetCamera()
    {
        if (motor.Active) motor.ResetCamera();
        else world.CameraControl.Reset();
    }

    public void LoadRecommendedCoursePreset(int preset) =>
        ReplaceMap(RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(preset)),
            preset == 1
                ? "추천 코스 2(갈림길, 허들 제외)를 길찾기 맵으로 불러왔습니다."
                : "추천 코스 1(기본, 허들 제외)을 길찾기 맵으로 불러왔습니다.");

    public void LoadCourseMap()
    {
        var source = motor != null && motor.CurrentCourseMap != null
            ? motor.CurrentCourseMap
            : RunningCourse.CreateMap(0);
        ReplaceMap(RunningCourse.MapWithoutHurdles(source),
            "현재 최종 장애물 달리기 코스 맵(허들 제외)을 불러왔습니다. 여기서 학습·저장한 AI를 최종 코스에서 바로 사용할 수 있습니다.");
    }

    public void SaveMap()
    {
        if (!AppliedDimensions()) return;
        view.PromptSaveMap(MapOriginKind.Navigation, onSaved: msg => view.SettingsStatus(msg));
    }

    public string SuggestNavigationMapName() => ModelLibrary.SuggestMapName(MapOriginKind.Navigation, Map);

    public bool SaveNavigationMapNamed(string rawName, bool overwrite, out string message)
    {
        if (!AppliedDimensions())
        {
            message = "먼저 적용된 맵 크기를 확인하세요.";
            return false;
        }
        try
        {
            ModelLibrary.SaveMapEntry(rawName, MapOriginKind.Navigation, Map, overwrite, out string finalName);
            message = $"'{finalName}' 맵을 저장했습니다.";
            view.SettingsStatus(message);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            message = "맵 저장 실패. " + ex.Message;
            view.SettingsStatus(message);
            return false;
        }
        catch
        {
            message = "맵을 저장하는 중 오류가 발생했습니다.";
            view.SettingsStatus(message);
            return false;
        }
    }

    public void LoadMap()
    {
        view.OpenMapPicker(forCourse: false);
    }

    public bool LoadSavedNavigationMap(SavedMapEntry entry, out string message)
    {
        try
        {
            var loadedMap = ModelLibrary.LoadSavedMap(entry);
            bool hasHurdles = false;
            foreach (var o in loadedMap.Obstacles)
                if (o.Kind == ObstacleKind.Hurdle) { hasHurdles = true; break; }

            var navMap = hasHurdles ? RunningCourse.MapWithoutHurdles(loadedMap) : loadedMap;
            message = hasHurdles
                ? $"'{entry.name}' 맵을 불러왔습니다. (코스 허들은 길찾기용으로 자동 제외됨)"
                : $"'{entry.name}' 맵을 불러왔습니다.";
            ReplaceMap(navMap, message);
            return true;
        }
        catch (InvalidDataException ex)
        {
            message = "맵 불러오기 실패. " + ex.Message;
            view.SettingsStatus(message);
            return false;
        }
        catch
        {
            message = "저장된 맵을 불러오는 중 오류가 발생했습니다.";
            view.SettingsStatus(message);
            return false;
        }
    }

    public void SaveNavigationSettings()
    {
        if (!view.UsesLearning) return;
        if (!TrySettings(out _)) return;
        view.PromptSaveNavigationSettings();
    }

    public string SuggestNavigationSettingsName() => ModelLibrary.SuggestNavigationSettingsName(view.Learning, Map);

    public bool SaveNavigationSettingsNamed(string rawName, bool overwrite, out string message)
    {
        if (!TrySettings(out _))
        {
            message = "현재 입력된 길찾기 설정 범위를 확인하세요.";
            return false;
        }
        try
        {
            var prefs = view.CaptureNavigationSettings();
            prefs.usesLearning = true;
            NavigationModel activeModel = null;
            if (ready && policy != null && learningSettings != null && policy.Method == view.Learning)
            {
                activeModel = NavigationModel.Capture(policy, policy.Method, Map, learningSettings.MaxSteps,
                    legacyAngles, legacyCardinalOnly);
            }
            else if (latestNavigation != null && latestNavigation.method == view.Learning &&
                     latestNavigation.HasTrainedPolicy() && latestNavigation.MatchesMapKey(Map))
            {
                activeModel = latestNavigation;
            }

            ModelLibrary.SaveNavigationSettingsEntry(rawName, prefs, activeModel, Map, overwrite, out string finalName);
            if (activeModel != null)
            {
                latestNavigation = activeModel;
                selectedNavigationModelName = finalName;
            }
            message = $"'{finalName}' 길찾기 설정을 통합 저장소에 저장했습니다.";
            view.SettingsStatus(message);
            view.RefreshSelectedModelLabels();
            return true;
        }
        catch (Exception ex)
        {
            message = "설정 저장 실패: " + ex.Message;
            view.SettingsStatus(message);
            return false;
        }
    }

    public void LoadNavigationSettings()
    {
        view.OpenNavigationModelPicker(forCourse: false);
    }

    void RememberNavigation()
    {
        LearningMethod actualMethod = ActivePolicyMethod;
        latestNavigation = NavigationModel.Capture(policy, actualMethod, Map, learningSettings.MaxSteps,
            legacyAngles, legacyCardinalOnly);
        latestNavigation.hasSettings = true;
        latestNavigation.savedSettings = view.CaptureNavigationSettings();
        latestNavigation.savedSettings.usesLearning = true;
        latestNavigation.savedSettings.learning = actualMethod;
        latestNavigation.hasSavedMap = true;
        latestNavigation.savedMap = MapData.Capture(Map);
        latestTrainedNavMap = MapData.Capture(Map).Restore();
        latestTrainedNavVersion++;
        selectedNavigationModelName = null;
        view?.RefreshSelectedModelLabels();
    }

    public bool TryNavigationModel(out NavigationModel model, out string message)
    {
        try
        {
            model = latestNavigation;
            string loadedName = selectedNavigationModelName;
            if (model == null)
            {
                var saved = ModelLibrary.ListNavigationModels();
                if (saved.Count > 0)
                {
                    model = ModelLibrary.LoadNavigationModel(saved[0]);
                    loadedName = saved[0].name;
                }
                else
                {
                    model = DataFiles.Load<NavigationModel>("navigation-model");
                    loadedName = null;
                }
            }
            model.Validate();
            latestNavigation = model;
            selectedNavigationModelName = loadedName;
            message = "";
            return true;
        }
        catch (Exception ex)
        {
            if (latestNavigation != null)
            {
                try { latestNavigation.Validate(); }
                catch { latestNavigation = null; selectedNavigationModelName = null; }
            }
            model = null;
            message = "사용할 학습한 AI 길찾기 모델이 없습니다. " + ex.Message;
            return false;
        }
    }

    public string SuggestNavigationModelName() =>
        ModelLibrary.SuggestNavigationName(ready && policy != null ? policy.Method : view.Learning, Map);

    public bool NavigationModelNameExists(string rawName) =>
        ModelLibrary.ModelNameExists(ModelCategory.Navigation, rawName);

    public void SaveNavigation()
    {
        if (!ready || running != null || policy == null)
        {
            view.RunStatus("시연이 끝난 뒤, 학습 또는 불러온 모델을 저장할 수 있습니다.");
            return;
        }
        view.PromptSaveNavigationModel(onSaved: null);
    }

    public bool SaveNavigationInline(out string message) =>
        SaveNavigationNamed(SuggestNavigationModelName(), overwrite: true, out message);

    public bool SaveNavigationNamed(string rawName, bool overwrite, out string message)
    {
        if (!ready || running != null || policy == null)
        {
            message = "시연이 끝난 뒤, 학습 또는 불러온 모델을 저장할 수 있습니다.";
            view.RunStatus(message);
            return false;
        }
        try
        {
            RememberNavigation();
            ModelLibrary.SaveNavigationModel(rawName, latestNavigation, Map, overwrite, out string finalName);
            navModelSaved = true;
            selectedNavigationModelName = finalName;
            message = $"'{finalName}' 길찾기 모델로 저장했습니다.";
            view.RunStatus(message);
            view.RefreshSelectedModelLabels();
            return true;
        }
        catch (Exception ex)
        {
            message = "길찾기 저장 실패: " + ex.Message;
            view.RunStatus(message);
            return false;
        }
    }

    public void OpenSavedNavigation()
    {
        view.OpenNavigationModelPicker(forCourse: false);
    }

    public bool OpenSavedNavigationEntry(SavedModelEntry entry, out string message) =>
        SelectSavedNavigationInSettings(entry, out message);

    public bool SelectSavedNavigationInSettings(SavedModelEntry entry, out string message)
    {
        try
        {
            var bundle = ModelLibrary.LoadNavigationBundle(entry);

            // 1) 함께 저장된 길찾기 맵이 있으면 먼저 복원 (구버전 항목은 현재 맵 유지)
            bool restoredMap = false;
            string mapInfo = "";
            if (bundle.TryRestoreSavedMap(out var savedNavMap))
            {
                var navMap = RunningCourse.MapWithoutHurdles(savedNavMap);
                ReplaceMap(navMap, $"'{entry.name}'에 저장된 맵({navMap.Width}×{navMap.Depth})을 복원했습니다.");
                latestTrainedNavMap = MapData.Capture(navMap).Restore();
                restoredMap = true;
                mapInfo = $"맵({navMap.Width}×{navMap.Depth})과 ";
            }

            // 2) 저장된 설정 전체 복원 + AI 학습 탭 및 해당 알고리즘 자동 선택
            if (bundle.HasValidSettings())
            {
                var prefs = bundle.savedSettings;
                prefs.usesLearning = true;
                if (bundle.HasTrainedPolicy())
                    prefs.learning = bundle.method;
                if (!view.RestoreNavigationSettings(prefs))
                    view.UseLearningMethod(bundle.method);
            }
            else
            {
                view.UseLearningMethod(bundle.method);
            }

            // 3) 학습된 모델 가중치가 포함된 경우 현재 화면에 즉시 연결
            if (bundle.HasTrainedPolicy())
            {
                latestNavigation = bundle;
                selectedNavigationModelName = entry.name;
                view.SetNavDemoSource(MotorSource.Learned);
                ClearPolicy();
                try
                {
                    var restoredPolicy = bundle.CreatePolicy(Map);
                    policy = restoredPolicy;
                    policyMethod = policy.Method;
                    learningSettings = new LearningSettings { MaxSteps = bundle.maxSteps };
                    legacyAngles = bundle.legacyAngles;
                    legacyCardinalOnly = bundle.cardinalOnly;
                    loaded = ready = true;
                    view.TrainedValues(ParameterText("불러온 가중치와 편향", policy.Network?.Parameters), policy.Network?.Parameters);
                }
                catch
                {
                    // 다른 맵 Q-learning 등 즉시 CreatePolicy가 불가해도 모델과 설정은 연결 유지(이전 세션 정책은 이미 정리됨)
                }
                message = $"'{entry.name}' ({SimulationView.LearningNames[(int)bundle.method]})의 {mapInfo}모델·설정을 불러왔습니다. '시연 실행'으로 바로 확인할 수 있습니다.";
            }
            else
            {
                message = restoredMap
                    ? $"'{entry.name}' ({SimulationView.LearningNames[(int)bundle.method]})의 {mapInfo}설정을 불러왔습니다. '학습 시작'으로 학습을 진행하세요."
                    : $"'{entry.name}' ({SimulationView.LearningNames[(int)bundle.method]}) 설정을 불러왔습니다. '학습 시작'으로 학습을 진행하세요.";
            }

            view.SettingsStatus(message);
            view.RefreshSelectedModelLabels();
            return true;
        }
        catch (Exception ex)
        {
            message = "길찾기 불러오기 실패: " + ex.Message;
            view.SettingsStatus(message);
            return false;
        }
    }

    public bool SelectSavedNavigationForCourse(SavedModelEntry entry, out string message)
    {
        if (motor != null && motor.IsRunning)
        {
            message = "실행 중에는 길찾기 모델을 변경할 수 없습니다. 먼저 중지하세요.";
            view?.MotorStatus(message, "");
            return false;
        }
        try
        {
            var model = ModelLibrary.LoadNavigationModel(entry);
            latestNavigation = model;
            selectedNavigationModelName = entry.name;
            string mapNote = "";
            if (model.TryRestoreSavedMap(out var savedNavMap))
            {
                latestTrainedNavMap = MapData.Capture(savedNavMap).Restore();
                string openSavedKey = RunningCourse.MapWithoutHurdles(savedNavMap).MapKey();
                string curOpenKey = motor != null && motor.CurrentCourseMap != null
                    ? RunningCourse.MapWithoutHurdles(motor.CurrentCourseMap).MapKey()
                    : "";
                string c1OpenKey = RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(0)).MapKey();
                string c2OpenKey = RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(1)).MapKey();

                if (openSavedKey != curOpenKey)
                {
                    if (openSavedKey == c1OpenKey)
                    {
                        motor?.LoadRecommendedCourse(0);
                        mapNote = " 저장된 길찾기 맵과 일치하는 추천 코스 1(허들 포함)로 자동 맞췄습니다.";
                    }
                    else if (openSavedKey == c2OpenKey)
                    {
                        motor?.LoadRecommendedCourse(1);
                        mapNote = " 저장된 길찾기 맵과 일치하는 추천 코스 2(허들 포함)로 자동 맞췄습니다.";
                    }
                    else
                    {
                        mapNote = " 현재 코스 맵과 구조가 다릅니다. '코스 맵 편집 → 코스 맵 불러오기'에서 해당 맵을 맞춰 사용할 수 있습니다.";
                    }
                }
            }
            message = $"'{entry.name}' 길찾기 AI 모델을 최종 코스에 선택했습니다.{mapNote}";
            view.MotorStatus(message, "");
            view.RefreshSelectedModelLabels();
            return true;
        }
        catch (Exception ex)
        {
            message = "길찾기 모델 선택 실패: " + ex.Message;
            view.MotorStatus(message, "");
            return false;
        }
    }

    public string LoadModelsFromLeaderboard(LeaderboardEntry entry)
    {
        if (entry == null) return "불러올 기록이 없습니다.";
        // 진행 중인 길찾기·물리 시뮬레이션을 결과 모달 없이 안전하게 중지해 Idle 상태로 정리한 뒤 적용한다.
        StopInternal(rememberModel: false);
        if (motor != null && motor.Active && motor.IsExternalNavigation)
        {
            motor.Close();
            if (world != null) world.gameObject.SetActive(true);
        }
        else if (motor != null)
        {
            motor.StopSilently();
        }
        var snap = ModelLibrary.LoadLeaderboardSnapshot(entry.id);

        // 1) 걷기 학습 화면 열려 있음
        if (motor.Active && !motor.IsCourseMode && !motor.IsExternalNavigation && motor.CurrentTask == MotorTask.Walk)
        {
            if (CurrentCharacter != entry.character) SetCharacterKind(entry.character);
            if (snap != null && snap.hasWalkSettings && snap.walkSettings != null)
            {
                view.ApplyMotorSettings(snap.walkSettings);
                view.SetMotorPlayback(snap.walkShowAllEpisodes);
                view.SetWalkTarget(snap.walkTarget);
            }
            if (entry.walkSource == MotorSource.Learned && snap != null && snap.hasWalkModel && snap.walkModel != null)
            {
                motor.ApplyModelSnapshot(MotorTask.Walk, entry.character, snap.walkModel, $"{entry.recordName} (걷기)");
                view.SetMotorDemoSource(MotorSource.Learned);
                string msg = $"'{entry.recordName}'의 걷기 모델과 설정을 불러왔습니다. '시연 실행'으로 바로 확인할 수 있습니다.";
                view.MotorStatus(msg, "");
                return msg;
            }
            view.SetMotorDemoSource(MotorSource.Prepared);
            string prepMsg = $"'{entry.recordName}' 기록은 기본 추천 걷기를 사용했습니다. 기본 추천 버전으로 전환했습니다.";
            view.MotorStatus(prepMsg, "");
            return prepMsg;
        }

        // 2) 점프 학습 화면 열려 있음
        if (motor.Active && !motor.IsCourseMode && !motor.IsExternalNavigation && motor.CurrentTask == MotorTask.Jump)
        {
            if (CurrentCharacter != entry.character) SetCharacterKind(entry.character);
            if (snap != null && snap.hasJumpSettings && snap.jumpSettings != null)
            {
                view.ApplyMotorSettings(snap.jumpSettings);
                view.SetMotorPlayback(snap.jumpShowAllEpisodes);
            }
            if (entry.jumpSource == MotorSource.Learned && snap != null && snap.hasJumpModel && snap.jumpModel != null)
            {
                motor.ApplyModelSnapshot(MotorTask.Jump, entry.character, snap.jumpModel, $"{entry.recordName} (점프)");
                view.SetMotorDemoSource(MotorSource.Learned);
                string msg = $"'{entry.recordName}'의 점프 모델과 설정을 불러왔습니다. '시연 실행'으로 바로 확인할 수 있습니다.";
                view.MotorStatus(msg, "");
                return msg;
            }
            view.SetMotorDemoSource(MotorSource.Prepared);
            string prepMsg = $"'{entry.recordName}' 기록은 기본 추천 점프를 사용했습니다. 기본 추천 버전으로 전환했습니다.";
            view.MotorStatus(prepMsg, "");
            return prepMsg;
        }

        // 3) 길찾기 화면 열려 있음 (현재 길찾기 화면에 즉시 적용: 코스 맵 허들 제외 + 모델/설정)
        if (!motor.Active && world != null && world.gameObject.activeSelf)
        {
            if (!editing) BackToSettings();
            bool restoredMap = false;
            if (ModelLibrary.TryLoadLeaderboardMap(entry.id, out var lbCourseMap))
            {
                ReplaceMap(RunningCourse.MapWithoutHurdles(lbCourseMap),
                    $"'{entry.recordName}'의 코스 맵(허들 제외)을 길찾기 맵으로 불러왔습니다.");
                restoredMap = true;
            }
            string mapNote = restoredMap ? "코스 맵(허들 제외)과 " : "";
            if (snap != null && snap.hasNavSettings && snap.navSettings != null)
            {
                var prefs = snap.navSettings;
                prefs.usesLearning = true;
                view.RestoreNavigationSettings(prefs);
            }
            if (snap != null && snap.hasNavModel && snap.navModel != null && snap.navModel.HasTrainedPolicy())
            {
                latestNavigation = snap.navModel;
                selectedNavigationModelName = $"{entry.recordName} (길찾기)";
                view.UseLearningMethod(snap.navModel.method);
                view.SetNavDemoSource(MotorSource.Learned);
                view.RefreshSelectedModelLabels();
                string msg = $"'{entry.recordName}'의 {mapNote}길찾기 AI 모델과 설정을 불러왔습니다. '시연 실행'으로 바로 확인할 수 있습니다.";
                view.SettingsStatus(msg);
                return msg;
            }
            if (entry.navMode == CourseNavMode.Classical)
            {
                view.SelectNavigationSearch(entry.courseSearch);
                string msg = restoredMap
                    ? $"'{entry.recordName}'의 코스 맵(허들 제외)을 불러오고 일반 탐색({SimulationView.SearchNames[(int)entry.courseSearch]})으로 전환했습니다."
                    : $"'{entry.recordName}' 기록은 일반 탐색({SimulationView.SearchNames[(int)entry.courseSearch]})을 사용했습니다. 해당 탐색 방식으로 전환했습니다.";
                view.SettingsStatus(msg);
                return msg;
            }
            view.UseLearningMethod(entry.courseRecommendedAi);
            view.SetNavDemoSource(MotorSource.Prepared);
            view.RefreshSelectedModelLabels();
            string recMsg = restoredMap
                ? $"'{entry.recordName}'의 코스 맵(허들 제외)을 불러오고 추천 AI({SimulationView.LearningNames[(int)entry.courseRecommendedAi]})로 전환했습니다."
                : $"'{entry.recordName}' 기록은 추천 AI({SimulationView.LearningNames[(int)entry.courseRecommendedAi]})를 사용했습니다. 해당 알고리즘으로 전환했습니다.";
            view.SettingsStatus(recMsg);
            return recMsg;
        }

        // 4) 최종 장애물 달리기 화면 (또는 학습 선택 메뉴에서는 최종 장애물 달리기로 이동해 일괄 적용)
        if (!motor.Active || !motor.IsCourseMode)
            OpenMotor(MotorTask.Walk, true);

        if (CurrentCharacter != entry.character) SetCharacterKind(entry.character);

        if (entry.walkSource == MotorSource.Learned && snap != null && snap.hasWalkModel && snap.walkModel != null)
        {
            motor.ApplyModelSnapshot(MotorTask.Walk, entry.character, snap.walkModel, $"{entry.recordName} (걷기)");
            view.SetCourseWalkSource(MotorSource.Learned);
        }
        else view.SetCourseWalkSource(MotorSource.Prepared);

        if (entry.jumpSource == MotorSource.Learned && snap != null && snap.hasJumpModel && snap.jumpModel != null)
        {
            motor.ApplyModelSnapshot(MotorTask.Jump, entry.character, snap.jumpModel, $"{entry.recordName} (점프)");
            view.SetCourseJumpSource(MotorSource.Learned);
        }
        else view.SetCourseJumpSource(MotorSource.Prepared);

        if (entry.navMode == CourseNavMode.LearnedAi && snap != null && snap.hasNavModel &&
            snap.navModel != null && snap.navModel.HasTrainedPolicy())
        {
            latestNavigation = snap.navModel;
            selectedNavigationModelName = $"{entry.recordName} (길찾기)";
            view.SetCourseNavMode(CourseNavMode.LearnedAi);
        }
        else if (entry.navMode == CourseNavMode.RecommendedAi)
        {
            view.SetCourseNavMode(CourseNavMode.RecommendedAi);
            view.SetCourseRecommendedAi(entry.courseRecommendedAi);
        }
        else
        {
            view.SetCourseNavMode(CourseNavMode.Classical);
            view.SetCourseSearch(entry.courseSearch);
        }

        if (snap != null && snap.courseTimeLimit >= MotorSimulation.MinCourseTimeLimit &&
            snap.courseTimeLimit <= MotorSimulation.MaxCourseTimeLimit)
        {
            view.SetCourseTimeLimit(snap.courseTimeLimit);
        }

        string doneMsg;
        if (ModelLibrary.TryLoadLeaderboardMap(entry.id, out var savedCourseMap))
        {
            doneMsg = $"리더보드 기록 '{entry.recordName}'의 코스 맵({savedCourseMap.Width}×{savedCourseMap.Depth})과 모델 조합을 불러왔습니다. '최종 달리기 실행'으로 확인하세요.";
            motor.ApplyLeaderboardCourseMap(savedCourseMap, doneMsg);
        }
        else
        {
            // 구버전 스냅샷(맵 미포함) 하위 호환: 추천 코스 1/2 자동 일치
            string courseName = entry.courseName ?? "";
            if (courseName.Contains("추천 코스 1")) motor.LoadRecommendedCourse(0);
            else if (courseName.Contains("추천 코스 2")) motor.LoadRecommendedCourse(1);
            doneMsg = string.IsNullOrEmpty(courseName)
                ? $"'{entry.recordName}' 조합을 불러왔습니다. '최종 달리기 실행'으로 확인하세요."
                : $"'{entry.recordName}' 조합({courseName})을 불러왔습니다. '최종 달리기 실행'으로 확인하세요.";
            view.MotorStatus(doneMsg, "");
        }

        view.RefreshSelectedModelLabels();
        return doneMsg;
    }
}
