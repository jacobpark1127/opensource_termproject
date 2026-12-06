using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 외부 테스트 패키지 의존성 없이 핵심 시뮬레이션 로직(맵, 가시성 탐색, 신경망, RL 정책,
/// 물리 최적화, JSON 직렬화/호환성)을 검증하는 경량 Editor 단위 테스트 러너.
/// </summary>
public static class CoreUnitTests
{
    sealed class TestFailureException : Exception
    {
        public TestFailureException(string message) : base(message) { }
    }

    static void Assert(bool condition, string message)
    {
        if (!condition) throw new TestFailureException(message);
    }

    [MenuItem("Tools/Technyong/Run Core Unit Tests")]
    public static void RunFromMenu()
    {
        int failed = ExecuteAll(out int passed);
        if (failed == 0)
            Debug.Log($"[CoreUnitTests] ALL PASSED ({passed}/{passed})");
        else
            Debug.LogError($"[CoreUnitTests] FAILED ({failed} failed, {passed} passed)");
    }

    public static void RunBatch()
    {
        int failed = ExecuteAll(out int passed);
        Debug.Log($"[CoreUnitTests] BATCH SUMMARY: passed={passed}, failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }

    static int ExecuteAll(out int passed)
    {
        var cases = new (string Name, Action Test)[]
        {
            ("ContinuousMap_CollisionAndGeodesic", TestContinuousMap),
            ("VisibilitySearch_AllFourAlgorithms", TestVisibilitySearch),
            ("VisibilitySearch_BlockedMapReturnsEmpty", TestVisibilitySearchBlocked),
            ("QNetwork_ForwardBackwardAndInitParameters", TestQNetwork),
            ("LearningPolicies_TrainingStepsAndValidation", TestLearningPolicies),
            ("MotorPolicyAndOptimizer_InitAndCompatibility", TestMotorPolicyAndOptimizer),
            ("DataFiles_SerializationAndValidation", TestDataFilesAndSerialization),
            ("EarlyStopping_NavigationAndMotorStateTransitions", TestEarlyStoppingAndContinuation),
            ("LearnedAi_CourseHurdleAndCrossMapTransfer", TestLearnedAiCourseAndTransfer),
            ("ModelLibrary_MultiModelAndLeaderboardTop5", TestModelLibraryAndLeaderboard),
            ("ModelLibrary_PerCharacterLeaderboardTop5", TestPerCharacterLeaderboard),
            ("ModelLibrary_IndividualCategoryReset", TestIndividualCategoryReset),
            ("ModelLibrary_NamedMapsAndReset", TestNamedMapsAndReset),
            ("ModelLibrary_LeaderboardMapSnapshotAndUnifiedMapList", TestLeaderboardMapSnapshot),
            ("ModelLibrary_NavigationMapSnapshotRoundTrip", TestNavigationMapSnapshotRoundTrip),
            ("ModelLibrary_LeaderboardEvictionDetectionAndBackup", TestLeaderboardEvictionAndBackup),
            ("ModelLibrary_LeaderboardExportSurvivesResetAndReload", TestLeaderboardExportSurvivesReset),
            ("ModelLibrary_PreparedLeaderboardExportWalkJumpAndMap", TestPreparedLeaderboardExport),
            ("MotorOptimizer_OddResumePairAlignmentAndPreUpdateBestCenter", TestMotorOptimizerOddResumeAndBestCenter),
            ("NavigationPolicy_MethodPreservedAcrossUiTabSwitch", TestNavigationPolicyMethodPreserved),
            ("RunningCourse_MultiHurdleChainFallsBackToApproach", TestMultiHurdleChainFallbackToApproach),
            ("LearningPolicy_LowGoalRewardUsesReachedFlag", TestLowGoalRewardReachedFlag),
            ("ContinuousMap_BoundaryAdjacentGoalPotentialAndObserve", TestBoundaryAdjacentGoalPotentialAndObserve),
            ("ModelLibrary_CharacterScopedMotorCategoryReset", TestCharacterScopedMotorReset),
            ("SimulationView_WeightsAutoCloseWhenShowWeightsInactive", TestWeightsAutoCloseNoNre),
            ("RL_TruncationBootstrapCheckpointSyncAndLrFloor", TestRlTruncationBootstrapAndCheckpointSync),
            ("ContinuousMap_StepInsideGoalAndInvalidScale", TestContinuousMapStepInsideGoalAndScaleGuard),
            ("RunningCourse_SequentialHurdlesAndCloseStartGoal", TestRunningCourseSequentialHurdlesWithHurdle),
            ("ModelLibrary_LegacySyncMapMismatchAndPathSafety", TestModelLibraryLegacySyncAndPathSafety),
            ("UI_NanGuardAndHeadlessMotorStage", TestViewNanGuardAndHeadlessStage),
            ("DefensiveGuards_QNetworkRigMapAndCapture", TestDefensiveGuardsLowFixes),
        };

        passed = 0;
        int failed = 0;
        foreach (var (name, test) in cases)
        {
            try
            {
                test();
                passed++;
                Debug.Log($"[CoreUnitTests] PASS: {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Debug.LogError($"[CoreUnitTests] FAIL: {name} -> {ex.Message}");
            }
        }
        return failed;
    }

    static void TestContinuousMap()
    {
        var map = new ContinuousMap(10, 10);
        Assert(map.PointClear(map.Start), "Start must be clear on empty map.");
        Assert(map.PointClear(map.Goal), "Goal must be clear on empty map.");
        Assert(map.SegmentClear(map.Start, map.Goal), "Direct segment must be clear on empty map.");
        Assert(!map.PointClear(new Vector2(0.1f, 5f)), "Point inside boundary radius must not be clear.");

        var centerWall = new MapObstacle(ObstacleKind.Wall, new Vector2(5f, 5f), 0f, 1f);
        Assert(map.TryObstacle(-1, centerWall, out string err), "Center wall placement failed: " + err);
        Assert(!map.PointClear(new Vector2(5f, 5f)), "Wall center must be blocked.");
        Assert(!map.SegmentClear(new Vector2(5f, 2f), new Vector2(5f, 8f)), "Segment through wall must be blocked.");

        float[] geo = map.GeodesicPotential();
        Assert(geo != null && geo.Length == map.BinCount, "GeodesicPotential length mismatch.");
        var startObs = map.Observe(map.Start, false, false);
        Assert(DataFiles.Finite(geo[startObs.Bin]), "Start bin must have finite geodesic distance.");
    }

    static void TestVisibilitySearch()
    {
        var course = RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(0));
        var lengths = new Dictionary<SearchMethod, float>();

        foreach (SearchMethod method in Enum.GetValues(typeof(SearchMethod)))
        {
            var res = VisibilitySearch.Find(course, method);
            Assert(res.Path.Count >= 2, $"{method} failed to find a path.");
            Assert(Vector2.Distance(res.Path[0], course.Start) < 1e-4f, $"{method} path must begin at Start.");
            Assert(Vector2.Distance(res.Path[res.Path.Count - 1], course.Goal) < 1e-4f, $"{method} path must end at Goal.");

            float totalLen = 0f;
            for (int i = 0; i < res.Path.Count - 1; i++)
            {
                Assert(course.SegmentClear(res.Path[i], res.Path[i + 1]), $"{method} segment {i} intersects obstacle.");
                totalLen += Vector2.Distance(res.Path[i], res.Path[i + 1]);
            }
            lengths[method] = totalLen;
        }

        Assert(Mathf.Abs(lengths[SearchMethod.AStar] - lengths[SearchMethod.Dijkstra]) < 1e-3f,
            $"A* ({lengths[SearchMethod.AStar]:F4}) and Dijkstra ({lengths[SearchMethod.Dijkstra]:F4}) optimal lengths must match.");
    }

    static void TestVisibilitySearchBlocked()
    {
        var map = new ContinuousMap(8, 8);
        map.TryEndpoint(new Vector2(1.5f, 1.5f), true, out _);
        map.TryEndpoint(new Vector2(6.5f, 6.5f), false, out _);
        // 가로 전체를 벽으로 완전히 차단
        map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(1.6f, 4f), 0f, 1f), out _);
        map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(4.0f, 4f), 0f, 1f), out _);
        map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(6.4f, 4f), 0f, 1f), out _);

        var res = VisibilitySearch.Find(map, SearchMethod.AStar);
        Assert(res.Path.Count == 0, "Completely blocked map must return an empty path.");
    }

    static void TestQNetwork()
    {
        float[] r1 = QNetwork.CreateRandomParameters();
        float[] r2 = QNetwork.CreateRandomParameters();
        Assert(DataFiles.ValidNumbers(r1, QNetwork.ParameterCount, 10f), "Random QNetwork params invalid.");
        Assert(DataFiles.ValidNumbers(r2, QNetwork.ParameterCount, 10f), "Second random QNetwork params invalid.");
        Assert(!ArraysEqual(r1, r2), "Consecutive random QNetwork calls must produce distinct parameters.");

        float[] recDqn = QNetwork.CreateRecommendedParameters(LearningMethod.Dqn);
        float[] recRf = QNetwork.CreateRecommendedParameters(LearningMethod.Reinforce);
        Assert(DataFiles.ValidNumbers(recDqn, QNetwork.ParameterCount, 10f), "Recommended DQN params invalid.");
        Assert(DataFiles.ValidNumbers(recRf, QNetwork.ParameterCount, 10f), "Recommended REINFORCE params invalid.");
        Assert(!ArraysEqual(recDqn, recRf), "DQN and REINFORCE recommended params should be distinct.");

        var net = new QNetwork(new System.Random(7), r1);
        Assert(ArraysEqual(net.Parameters, r1), "QNetwork must copy provided initial parameters verbatim.");

        var state = new float[QNetwork.Input];
        for (int i = 0; i < state.Length; i++) state[i] = 0.25f * ((i % 3) - 1);
        float[] output = net.Predict(state);
        Assert(output.Length == QNetwork.Output, "QNetwork output size mismatch.");
        foreach (float v in output) Assert(DataFiles.Finite(v), "QNetwork Predict produced non-finite value.");

        var outGrad = new float[QNetwork.Output];
        outGrad[0] = 0.5f;
        outGrad[1] = -0.25f;
        var grad = new float[QNetwork.ParameterCount];
        net.AccumulateGradient(state, outGrad, grad);
        foreach (float g in grad) Assert(DataFiles.Finite(g), "QNetwork gradient contains non-finite value.");

        net.ApplyGradient(grad, 0.01f, 1);
        Assert(DataFiles.ValidNumbers(net.Parameters, QNetwork.ParameterCount, 100f),
            "QNetwork parameters became non-finite after ApplyGradient.");
    }

    static void TestLearningPolicies()
    {
        var map = new ContinuousMap(8, 8);
        foreach (LearningMethod method in Enum.GetValues(typeof(LearningMethod)))
        {
            var settings = LearningSettings.Recommended(method);
            float[] expectedInit = method == LearningMethod.QLearning ? null : QNetwork.CreateRandomParameters();
            settings.InitialParameters = expectedInit;

            var policy = LearningPolicy.Create(method, settings, map, new System.Random(42 + (int)method));
            if (expectedInit != null)
            {
                Assert(policy.Network != null, $"{method} must expose a QNetwork.");
                Assert(ArraysEqual(policy.Network.Parameters, expectedInit),
                    $"{method} must initialize network with exact InitialParameters.");
            }

            Vector2 pos = map.Start;
            var obs = map.Observe(pos, false, policy.Network != null);
            for (int step = 0; step < 40; step++)
            {
                var action = policy.Choose(obs, true);
                bool moved = map.Step(pos, action.Angle, out var next, out bool reached);
                float reward = moved ? (reached ? settings.GoalReward : settings.MoveReward) : settings.CollisionPenalty;
                var nextObs = moved ? map.Observe(next, false, policy.Network != null) : obs;
                bool done = reached || step == 39;
                policy.Observe(obs, action, reward, nextObs, done, reached);
                pos = next;
                obs = nextObs;
                if (done)
                {
                    policy.EndEpisode();
                    pos = map.Start;
                    obs = map.Observe(pos, false, policy.Network != null);
                }
            }

            var captured = NavigationModel.Capture(policy, method, map, settings.MaxSteps);
            captured.Validate();
            Assert(policy.Network == null || DataFiles.ValidNumbers(policy.Network.Parameters, QNetwork.ParameterCount, 1000f),
                $"{method} network parameters invalid after training steps.");
        }
    }

    static void TestMotorPolicyAndOptimizer()
    {
        float[] m1 = MotorPolicy.CreateRandomParameters();
        float[] m2 = MotorPolicy.CreateRandomParameters();
        Assert(DataFiles.ValidNumbers(m1, MotorPolicy.Parameters, 10f), "Random MotorPolicy params invalid.");
        Assert(!ArraysEqual(m1, m2), "Consecutive random MotorPolicy calls must be distinct.");

        float[] recWalkTech = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Technyong);
        float[] recJumpHuman = MotorPolicy.CreateRecommendedParameters(MotorTask.Jump, CharacterKind.Human);
        Assert(DataFiles.ValidNumbers(recWalkTech, MotorPolicy.Parameters, 10f), "Recommended Walk Technyong params invalid.");
        Assert(DataFiles.ValidNumbers(recJumpHuman, MotorPolicy.Parameters, 10f), "Recommended Jump Human params invalid.");
        Assert(!ArraysEqual(recWalkTech, recJumpHuman), "Task/character recommended motor params should differ.");

        var settings = MotorSettings.Recommended(MotorTask.Walk, CharacterKind.Technyong);
        settings.initial = recWalkTech;
        settings.manual = true;
        var opt = new MotorOptimizer(settings);
        Assert(ArraysEqual(opt.InitialCenter, recWalkTech), "MotorOptimizer must preserve exact InitialCenter.");

        float[] c1 = opt.Candidate();
        Assert(DataFiles.ValidNumbers(c1, MotorPolicy.Parameters, 10f), "Candidate +noise invalid.");
        opt.Observe(12.5f);
        float[] c2 = opt.Candidate();
        Assert(DataFiles.ValidNumbers(c2, MotorPolicy.Parameters, 10f), "Candidate -noise invalid.");
        opt.Observe(8.0f);
        Assert(opt.Pairs == 1, "Optimizer must complete 1 pair after 2 observations.");

        var model = opt.Model(MotorTask.Walk, CharacterKind.Technyong);
        Assert(model.Compatible(MotorTask.Walk, CharacterKind.Technyong), "Generated MotorModel must be compatible.");
        Assert(!model.Compatible(MotorTask.Jump, CharacterKind.Technyong), "MotorModel must reject mismatched task.");
        Assert(!model.Compatible(MotorTask.Walk, CharacterKind.Human), "MotorModel must reject mismatched character.");
    }

    static void TestDataFilesAndSerialization()
    {
        Assert(DataFiles.ValidNumbers(new[] { 0f, -10f, 10f }, 3, 10f), "Boundary finite values must pass.");
        Assert(!DataFiles.ValidNumbers(new[] { 0f, float.NaN, 1f }, 3, 10f), "NaN must fail ValidNumbers.");
        Assert(!DataFiles.ValidNumbers(new[] { 0f, 10.1f, 1f }, 3, 10f), "Out-of-range must fail ValidNumbers.");
        Assert(!DataFiles.ValidNumbers(new[] { 0f, 1f }, 3, 10f), "Wrong length must fail ValidNumbers.");

        // MapData JSON 왕복 (추천 코스 1 + 갈림길 미로 포함)
        var originalMap = RunningCourse.CreateMap(0);
        string mapJson = JsonUtility.ToJson(MapData.Capture(originalMap));
        var restoredMap = JsonUtility.FromJson<MapData>(mapJson).Restore();
        Assert(restoredMap.MapKey() == originalMap.MapKey(), "MapData JSON round-trip must preserve MapKey.");
        Assert(restoredMap.Obstacles.Count == originalMap.Obstacles.Count, "Obstacle count mismatch after Restore.");

        var mazeMap = ContinuousMap.ExampleMaze();
        var restoredMaze = JsonUtility.FromJson<MapData>(JsonUtility.ToJson(MapData.Capture(mazeMap))).Restore();
        Assert(restoredMaze.MapKey() == mazeMap.MapKey(), "ExampleMaze MapData JSON round-trip must succeed and preserve MapKey.");

        // NavigationModel JSON 왕복 + 손상 데이터 거부
        var dqnSettings = LearningSettings.Recommended(LearningMethod.Dqn);
        var dqn = LearningPolicy.Create(LearningMethod.Dqn, dqnSettings, originalMap, new System.Random(99));
        var navModel = NavigationModel.Capture(dqn, LearningMethod.Dqn, originalMap, dqnSettings.MaxSteps);
        string navJson = JsonUtility.ToJson(navModel);
        var restoredNav = JsonUtility.FromJson<NavigationModel>(navJson);
        restoredNav.Validate();
        var restoredPolicy = restoredNav.CreatePolicy(originalMap);
        Assert(restoredPolicy.Network != null && ArraysEqual(restoredPolicy.Network.Parameters, navModel.parameters),
            "Restored NavigationModel policy parameters mismatch.");

        restoredNav.version = 999;
        bool threw = false;
        try { restoredNav.Validate(); }
        catch (InvalidDataException) { threw = true; }
        Assert(threw, "Invalid NavigationModel version must throw InvalidDataException.");
    }

    static void TestEarlyStoppingAndContinuation()
    {
        // 1. NavigationEarlyStopper: 최소 에피소드·탐험률 조건 충족 전에는 조기 종료하지 않음
        var navStop = new NavigationEarlyStopper(enabled: true, targetEpisodes: 400, optimalDistance: 10f);
        Assert(navStop.MinEpisodes == 100, "MinEpisodes should be 25% of target.");
        Assert(!navStop.RecordEvaluation(50, 0.05f, true, 10.2f, 12, out bool b0) && b0,
            "Must not trigger before minEpisodes.");
        Assert(!navStop.RecordEvaluation(120, 0.25f, true, 10.2f, 12, out _),
            "Must not trigger while epsilon > 0.15.");
        Assert(!navStop.RecordEvaluation(140, 0.10f, true, 10.3f, 12, out _),
            "Must wait until required consecutive successes.");
        Assert(navStop.RecordEvaluation(160, 0.08f, true, 10.4f, 12, out _),
            "Must trigger on 4th consecutive near-optimal success with epsilon <= 0.15.");
        Assert(navStop.Triggered && !string.IsNullOrEmpty(navStop.Reason), "Triggered state and reason must be set.");

        // 이어서 더 학습 초기화: patience/상태 초기화 및 추가 구간 즉시 재종료 방지
        navStop.ResetForContinuation(disableEarlyStop: true);
        Assert(!navStop.Triggered && !navStop.Enabled && navStop.ConsecutiveSuccesses == 0,
            "ResetForContinuation must clear state and disable early stop.");
        Assert(!navStop.RecordEvaluation(200, 0.05f, true, 10.2f, 12, out _),
            "Disabled continuation stopper must not re-trigger.");

        // LearningPolicy.EnsureMinimumEpsilon: 가중치 보존 + 탐험률 하한 보정
        var map = new ContinuousMap(8, 8);
        var dqnCfg = LearningSettings.Recommended(LearningMethod.Dqn);
        dqnCfg.Epsilon = 0.02f;
        var dqn = LearningPolicy.Create(LearningMethod.Dqn, dqnCfg, map, new System.Random(123));
        float[] beforeWeights = (float[])dqn.Network.Parameters.Clone();
        dqn.EnsureMinimumEpsilon(0.12f);
        Assert(Mathf.Abs(dqn.Epsilon - 0.12f) < 1e-5f, "EnsureMinimumEpsilon must raise low epsilon to 0.12.");
        Assert(ArraysEqual(dqn.Network.Parameters, beforeWeights), "EnsureMinimumEpsilon must preserve weights.");

        // 2. MotorEarlyStopper + MotorOptimizer 최고 성능 파라미터 보존/복원
        var motorStop = new MotorEarlyStopper(enabled: true, minPairs: 6, requiredSuccessPairs: 4, improvementRatio: 0.015f);
        Assert(!motorStop.RecordPair(4, 20f, true), "Must not trigger before minPairs.");
        Assert(!motorStop.RecordPair(5, 20.1f, true), "Still below minPairs.");
        Assert(!motorStop.RecordPair(6, 15f, false), "Fall/failure must reset streak.");
        Assert(motorStop.ConsecutiveStableSuccessPairs == 0, "Streak must reset after failure.");
        Assert(!motorStop.RecordPair(7, 25f, true), "New best resets streak to 1.");
        Assert(!motorStop.RecordPair(8, 25.1f, true), "Streak 2.");
        Assert(!motorStop.RecordPair(9, 25.05f, true), "Streak 3.");
        Assert(motorStop.RecordPair(10, 25.02f, true), "Streak 4 at >= minPairs must trigger early stop.");
        Assert(motorStop.Triggered, "MotorEarlyStopper Triggered flag must be true.");

        var mCfg = MotorSettings.Recommended(MotorTask.Walk, CharacterKind.Technyong);
        mCfg.initial = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Technyong);
        mCfg.manual = true;
        var opt = new MotorOptimizer(mCfg);
        opt.Candidate(); opt.Observe(30f);
        opt.Candidate(); opt.Observe(20f);
        opt.TrackBest(25f, true);
        float[] snapshotBest = opt.BestCenter;
        // 이후 노이즈가 큰 나쁜 갱신이 들어와도 RestoreBestCenter로 최고 파라미터 복원
        opt.Candidate(); opt.Observe(-50f);
        opt.Candidate(); opt.Observe(50f);
        opt.TrackBest(0f, false);
        opt.RestoreBestCenter();
        var restoredModel = opt.Model(MotorTask.Walk, CharacterKind.Technyong);
        Assert(ArraysEqual(restoredModel.weights, snapshotBest), "RestoreBestCenter must restore best weights.");

        motorStop.ResetForContinuation(disableEarlyStop: true);
        Assert(!motorStop.Triggered && !motorStop.Enabled && !motorStop.RecordPair(11, 25f, true),
            "MotorEarlyStopper must not immediately re-trigger after ResetForContinuation.");
    }

    static NavigationModel TrainQuickNavModel(ContinuousMap map, LearningMethod method, int episodes, int seed)
    {
        var settings = LearningSettings.Recommended(method);
        settings.Episodes = episodes;
        settings.MaxSteps = 180;
        var rng = new System.Random(seed);
        var policy = LearningPolicy.Create(method, settings, map, rng);
        float[] geo = map.GeodesicPotential();
        float shapeScale = Mathf.Clamp(settings.GoalReward * .055f, 0f, 1.8f);

        for (int ep = 0; ep < episodes; ep++)
        {
            var pos = map.Start;
            var obs = map.Observe(pos, false, policy.Network != null);
            var visits = new int[map.BinCount];
            visits[obs.Bin] = 1;
            for (int step = 0; step < settings.MaxSteps; step++)
            {
                var action = policy.Choose(obs, true);
                bool moved = map.Step(pos, action.Angle, out var next, out bool reached);
                float reward = moved ? settings.MoveReward * Vector2.Distance(pos, next)
                    : settings.MoveReward + settings.CollisionPenalty;
                if (reached) reward += settings.GoalReward;
                var nextObs = moved ? map.Observe(next, false, policy.Network != null) : obs;
                float shaped = reward;
                if (moved)
                {
                    int v = ++visits[nextObs.Bin];
                    float curD = geo[obs.Bin], nextD = geo[nextObs.Bin];
                    if (DataFiles.Finite(curD) && DataFiles.Finite(nextD)) shaped += (curD - nextD) * shapeScale;
                    if (v > 1) shaped -= .18f * Mathf.Min(v - 1, 3);
                }
                else
                {
                    visits[obs.Bin]++;
                    if (method == LearningMethod.QLearning) shaped -= .15f;
                }
                bool done = reached || step == settings.MaxSteps - 1;
                policy.Observe(obs, action, shaped, nextObs, done, reached);
                obs = nextObs;
                pos = next;
                if (done) break;
            }
            policy.EndEpisode();
        }
        return NavigationModel.Capture(policy, method, map, settings.MaxSteps);
    }

    static void TestLearnedAiCourseAndTransfer()
    {
        var course1 = RunningCourse.CreateMap(0);
        var course2 = RunningCourse.CreateMap(1);
        var courses = new[] { course1, course2 };

        // 1) 최종 코스 맵(허들 제외)에서 학습한 Q-learning / DQN / REINFORCE -> 추천 코스 1·2 모두 정상 경로+허들 연결
        for (int c = 0; c < courses.Length; c++)
        {
            var course = courses[c];
            var openMap = RunningCourse.MapWithoutHurdles(course);
            foreach (LearningMethod method in Enum.GetValues(typeof(LearningMethod)))
            {
                int eps = method == LearningMethod.QLearning ? 280 : 120;
                var model = TrainQuickNavModel(openMap, method, eps, 500 + c * 31 + (int)method * 7);

                // openMap 및 원본 course(허들 포함) 모두 MapKey 호환 + 경로 산출 성공
                Assert(model.TryRoute(openMap, out var navPath, out string reasonOpen),
                    $"Course {c + 1} {method} TryRoute(openMap) failed: {reasonOpen}");
                Assert(model.TryRoute(course, out var navPathDirect, out string reasonDirect),
                    $"Course {c + 1} {method} TryRoute(course) failed: {reasonDirect}");
                Assert(string.IsNullOrEmpty(reasonDirect),
                    $"Same-course {method} should have empty transfer note, got: {reasonDirect}");

                var smoothed = RunningCourse.SmoothPolyline(openMap, navPath);
                Assert(RunningCourse.WithHurdle(course, smoothed, out var finalRoute, out var crossings, CharacterKind.Technyong),
                    $"Course {c + 1} {method} WithHurdle failed.");
                Assert(finalRoute.Count >= 4 && crossings.Count >= 1,
                    $"Course {c + 1} {method} must produce route with hurdle crossing.");
            }
        }

        // 2) 다른 맵(8x8 갈림길 미로)에서 학습한 Q-learning -> 명확한 해결 안내 메시지 반환
        var otherMap = ContinuousMap.ExampleMaze();
        var otherQ = TrainQuickNavModel(otherMap, LearningMethod.QLearning, 40, 777);
        Assert(!otherQ.TryRoute(course1, out _, out string qMismatchMsg),
            "Q-learning trained on different map must fail on course1.");
        Assert(qMismatchMsg.Contains("최종 코스 맵 불러오기") && qMismatchMsg.Contains("DQN·REINFORCE"),
            "Q-learning mismatch message must include actionable guidance: " + qMismatchMsg);

        // 3) 다른 맵(8x8 갈림길 미로)에서 학습한 DQN / REINFORCE -> 왕복 루프 없이 추천 코스 1·2 모두 허들 포함 경로 생성
        foreach (var method in new[] { LearningMethod.Dqn, LearningMethod.Reinforce })
        {
            var crossModel = TrainQuickNavModel(otherMap, method, 40, 888 + (int)method);
            for (int c = 0; c < courses.Length; c++)
            {
                var course = courses[c];
                var openMap = RunningCourse.MapWithoutHurdles(course);
                Assert(crossModel.TryRoute(openMap, out var navPath, out string note),
                    $"Cross-map {method} failed on Course {c + 1}: {note}");
                Assert(!string.IsNullOrEmpty(note), "Cross-map transfer should report transfer note.");
                var smoothed = RunningCourse.SmoothPolyline(openMap, navPath);
                Assert(RunningCourse.WithHurdle(course, smoothed, out var finalRoute, out var crossings, CharacterKind.Technyong),
                    $"Cross-map {method} WithHurdle failed on Course {c + 1}.");
                Assert(finalRoute.Count >= 4 && crossings.Count >= 1,
                    $"Cross-map {method} must cross hurdle on Course {c + 1}.");
            }
        }
    }

    static void TestModelLibraryAndLeaderboard()
    {
        // 1. 이름 정제 검증
        Assert(string.IsNullOrEmpty(ModelLibrary.SanitizeName("   ")), "Whitespace name must be rejected.");
        Assert(string.IsNullOrEmpty(ModelLibrary.SanitizeName("<>:\"/\\|?*")), "Invalid filename chars only must be rejected.");
        Assert(ModelLibrary.SanitizeName(" 테크뇽_모델/01 ") == "테크뇽_모델01", "SanitizeName must strip invalid chars and trim.");

        var createdModels = new List<SavedModelEntry>();
        var createdLbIds = new List<string>();
        try
        {
            // 2. 다중 모델 저장 (걷기 2개 + 중복 자동 번호 + 덮어쓰기)
            var walkModel = new MotorModel
            {
                version = 3,
                task = MotorTask.Walk,
                character = CharacterKind.Technyong,
                rig = MotorRig.LayoutFor(CharacterKind.Technyong),
                environment = MotorModel.EnvironmentFor(MotorTask.Walk, CharacterKind.Technyong),
                completedPairs = 12,
                observations = MotorPolicy.Features,
                actions = MotorPolicy.Outputs,
                weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Technyong)
            };

            string baseName = "__UnitTest_Walk_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            var e1 = ModelLibrary.SaveMotorModel(baseName, MotorTask.Walk, CharacterKind.Technyong, walkModel, overwrite: true, out string n1);
            createdModels.Add(e1);
            Assert(n1 == baseName, "First save name mismatch.");
            Assert(ModelLibrary.ModelNameExists(ModelCategory.Walk, baseName, CharacterKind.Technyong), "ModelNameExists must detect saved model.");

            var e2 = ModelLibrary.SaveMotorModel(baseName, MotorTask.Walk, CharacterKind.Technyong, walkModel, overwrite: false, out string n2);
            createdModels.Add(e2);
            Assert(n2 != baseName && n2.StartsWith(baseName), "Auto-numbered duplicate save must append suffix: " + n2);

            var list = ModelLibrary.ListMotorModels(MotorTask.Walk, CharacterKind.Technyong);
            Assert(list.Exists(x => x.id == e1.id) && list.Exists(x => x.id == e2.id), "Both multi-saved walk models must appear in list.");
            var loaded = ModelLibrary.LoadMotorModel(e1, MotorTask.Walk, CharacterKind.Technyong);
            Assert(loaded != null && loaded.Compatible(MotorTask.Walk, CharacterKind.Technyong) && ArraysEqual(loaded.weights, walkModel.weights),
                "Loaded walk model weights mismatch.");

            // 길찾기 다중 모델 저장/로드/삭제
            var course1 = RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(0));
            var navModel = TrainQuickNavModel(course1, LearningMethod.Dqn, 20, 912);
            string navName = "__UnitTest_Nav_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            var en = ModelLibrary.SaveNavigationModel(navName, navModel, course1, overwrite: true, out _);
            createdModels.Add(en);
            var loadedNav = ModelLibrary.LoadNavigationModel(en);
            Assert(loadedNav != null && loadedNav.method == LearningMethod.Dqn && ArraysEqual(loadedNav.parameters, navModel.parameters),
                "Loaded navigation model mismatch.");

            // 삭제 즉시 반영
            ModelLibrary.DeleteModelEntry(e2);
            createdModels.Remove(e2);
            Assert(!ModelLibrary.ListMotorModels(MotorTask.Walk, CharacterKind.Technyong).Exists(x => x.id == e2.id),
                "Deleted model must disappear from list immediately.");

            // 3. 리더보드 6개 등록 -> TOP 5 정렬 및 스냅샷 왕복 검증
            // 기존 리더보드 백업 후 검증 완료 시 복원
            var backupEntries = ModelLibrary.ListLeaderboard();
            var backupSnaps = new Dictionary<string, LeaderboardSnapshot>();
            foreach (var b in backupEntries) backupSnaps[b.id] = ModelLibrary.LoadLeaderboardSnapshot(b.id);
            foreach (var b in backupEntries) ModelLibrary.DeleteLeaderboardEntry(b.id);
            try
            {
                float[] times = { 22.5f, 11.2f, 15.8f, 9.4f, 18.0f, 13.1f };
                for (int i = 0; i < times.Length; i++)
                {
                    var entry = new LeaderboardEntry
                    {
                        timeSeconds = times[i],
                        distance = 15.0f,
                        collisions = 0,
                        jumpSummary = "성공",
                        character = CharacterKind.Technyong,
                        courseName = "추천 코스 1 (기본)",
                        walkLabel = "기본 추천 버전",
                        jumpLabel = "기본 추천 버전",
                        navLabel = "일반 탐색 · A*",
                        walkSource = MotorSource.Prepared,
                        jumpSource = MotorSource.Prepared,
                        navMode = CourseNavMode.Classical,
                        courseSearch = SearchMethod.AStar,
                        hasWalkModel = true
                    };
                    var snap = new LeaderboardSnapshot
                    {
                        hasWalkModel = true,
                        walkModel = walkModel,
                        hasNavModel = true,
                        navModel = navModel
                    };
                    ModelLibrary.SaveLeaderboardEntry($"__UnitTest_LB_{i}", entry, snap, out _, out _);
                    createdLbIds.Add(entry.id);
                }

                var top = ModelLibrary.ListLeaderboard();
                Assert(top.Count == ModelLibrary.MaxLeaderboardEntries, $"Leaderboard must cap at {ModelLibrary.MaxLeaderboardEntries}, got {top.Count}.");
                Assert(Mathf.Abs(top[0].timeSeconds - 9.4f) < 1e-3f, $"Rank 1 should be 9.4s, got {top[0].timeSeconds}.");
                Assert(Mathf.Abs(top[4].timeSeconds - 18.0f) < 1e-3f, $"Rank 5 should be 18.0s, got {top[4].timeSeconds}.");
                var snap1 = ModelLibrary.LoadLeaderboardSnapshot(top[0].id);
                Assert(snap1 != null && snap1.hasWalkModel && snap1.walkModel != null &&
                       ArraysEqual(snap1.walkModel.weights, walkModel.weights) &&
                       snap1.hasNavModel && snap1.navModel != null && snap1.navModel.method == LearningMethod.Dqn,
                    "Leaderboard snapshot round-trip failed.");

                string delId = top[0].id;
                ModelLibrary.DeleteLeaderboardEntry(delId);
                Assert(ModelLibrary.ListLeaderboard().Count == 4, "Leaderboard delete must remove entry immediately.");
            }
            finally
            {
                foreach (var e in ModelLibrary.ListLeaderboard()) ModelLibrary.DeleteLeaderboardEntry(e.id);
                foreach (var b in backupEntries)
                    ModelLibrary.SaveLeaderboardEntry(b.recordName, b, backupSnaps.TryGetValue(b.id, out var s) ? s : new LeaderboardSnapshot(), out _, out _);
            }
        }
        finally
        {
            foreach (var m in createdModels) ModelLibrary.DeleteModelEntry(m);
        }
    }

    static void TestPerCharacterLeaderboard()
    {
        var techWalk = new MotorModel
        {
            version = 3,
            task = MotorTask.Walk,
            character = CharacterKind.Technyong,
            rig = MotorRig.LayoutFor(CharacterKind.Technyong),
            environment = MotorModel.EnvironmentFor(MotorTask.Walk, CharacterKind.Technyong),
            completedPairs = 10,
            observations = MotorPolicy.Features,
            actions = MotorPolicy.Outputs,
            weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Technyong)
        };
        var humanWalk = new MotorModel
        {
            version = 3,
            task = MotorTask.Walk,
            character = CharacterKind.Human,
            rig = MotorRig.LayoutFor(CharacterKind.Human),
            environment = MotorModel.EnvironmentFor(MotorTask.Walk, CharacterKind.Human),
            completedPairs = 14,
            observations = MotorPolicy.Features,
            actions = MotorPolicy.Outputs,
            weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Human)
        };
        var course1 = RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(0));
        var navModel = TrainQuickNavModel(course1, LearningMethod.Dqn, 16, 941);

        // 기존 리더보드 백업 후 검증 완료 시 복원
        var backupEntries = ModelLibrary.ListLeaderboard();
        var backupSnaps = new Dictionary<string, LeaderboardSnapshot>();
        foreach (var b in backupEntries) backupSnaps[b.id] = ModelLibrary.LoadLeaderboardSnapshot(b.id);
        foreach (var b in backupEntries) ModelLibrary.DeleteLeaderboardEntry(b.id);

        try
        {
            LeaderboardEntry MakeEntry(CharacterKind ch, float time) => new LeaderboardEntry
            {
                timeSeconds = time,
                distance = 15.0f,
                collisions = 0,
                jumpSummary = "성공",
                character = ch,
                courseName = "추천 코스 1 (기본)",
                walkLabel = "사용자 학습 모델",
                jumpLabel = "기본 추천 버전",
                navLabel = "학습 AI · DQN",
                walkSource = MotorSource.Learned,
                jumpSource = MotorSource.Prepared,
                navMode = CourseNavMode.LearnedAi,
                hasWalkModel = true,
                hasNavModel = true
            };

            LeaderboardSnapshot MakeSnap(MotorModel walk) => new LeaderboardSnapshot
            {
                hasWalkModel = true,
                walkModel = walk,
                hasNavModel = true,
                navModel = navModel
            };

            // 1. 테크뇽 6개 저장 -> 상위 5개 유지 + 6위(22.5s) 스냅샷 정리
            float[] techTimes = { 22.5f, 11.2f, 15.8f, 9.4f, 18.0f, 13.1f };
            string evictedTechId = null;
            for (int i = 0; i < techTimes.Length; i++)
            {
                var entry = MakeEntry(CharacterKind.Technyong, techTimes[i]);
                bool saved = ModelLibrary.SaveLeaderboardEntry($"__Test_Tech_{i}", entry, MakeSnap(techWalk), out int rank, out string msg);
                Assert(saved && rank >= 1 && rank <= 5, $"Technyong run {i} ({techTimes[i]}s) should enter top 5: {msg}");
                Assert(msg.Contains("테크뇽 리더보드") && msg.Contains($"{rank}위"), $"Technyong save message mismatch: {msg}");
                if (i == 0) evictedTechId = entry.id;
            }
            // 느린 7번째 테크뇽 기록 거부 검증
            var slowTech = MakeEntry(CharacterKind.Technyong, 25.0f);
            bool slowTechSaved = ModelLibrary.SaveLeaderboardEntry("__Test_Tech_Slow", slowTech, MakeSnap(techWalk), out int slowTechRank, out string slowTechMsg);
            Assert(!slowTechSaved && slowTechRank == -1, "Slow Technyong record must be rejected.");
            Assert(slowTechMsg.Contains("테크뇽") && slowTechMsg.Contains("상위 5위"), $"Slow Technyong message mismatch: {slowTechMsg}");
            Assert(ModelLibrary.LoadLeaderboardSnapshot(evictedTechId) == null, "Evicted Technyong snapshot must be deleted.");
            Assert(ModelLibrary.LoadLeaderboardSnapshot(slowTech.id) == null, "Rejected Technyong snapshot must not be written.");

            // 2. 사람 6개 저장 -> 테크뇽 기록과 독립적으로 상위 5개 유지 + 6위(30.0s) 스냅샷 정리
            float[] humanTimes = { 30.0f, 14.5f, 19.2f, 8.8f, 21.0f, 12.0f };
            string evictedHumanId = null;
            for (int i = 0; i < humanTimes.Length; i++)
            {
                var entry = MakeEntry(CharacterKind.Human, humanTimes[i]);
                bool saved = ModelLibrary.SaveLeaderboardEntry($"__Test_Human_{i}", entry, MakeSnap(humanWalk), out int rank, out string msg);
                Assert(saved && rank >= 1 && rank <= 5, $"Human run {i} ({humanTimes[i]}s) should enter top 5: {msg}");
                Assert(msg.Contains("사람 리더보드") && msg.Contains($"{rank}위"), $"Human save message mismatch: {msg}");
                if (i == 0) evictedHumanId = entry.id;
            }
            // 느린 7번째 사람 기록 거부 검증
            var slowHuman = MakeEntry(CharacterKind.Human, 24.0f);
            bool slowHumanSaved = ModelLibrary.SaveLeaderboardEntry("__Test_Human_Slow", slowHuman, MakeSnap(humanWalk), out int slowHumanRank, out string slowHumanMsg);
            Assert(!slowHumanSaved && slowHumanRank == -1, "Slow Human record must be rejected.");
            Assert(slowHumanMsg.Contains("사람") && slowHumanMsg.Contains("상위 5위"), $"Slow Human message mismatch: {slowHumanMsg}");
            Assert(ModelLibrary.LoadLeaderboardSnapshot(evictedHumanId) == null, "Evicted Human snapshot must be deleted.");
            Assert(ModelLibrary.LoadLeaderboardSnapshot(slowHuman.id) == null, "Rejected Human snapshot must not be written.");

            // 3. 캐릭터별 독립 상위 5개(총 10개) 정렬 및 영구 저장 파일 복원 검증
            string lbPath = Path.Combine(Application.persistentDataPath, "Technyong", "course-leaderboard.json");
            Assert(File.Exists(lbPath), "course-leaderboard.json must exist on disk.");
            string rawJson = File.ReadAllText(lbPath);
            Assert(rawJson.Contains("__Test_Tech_3") && rawJson.Contains("__Test_Human_3"), "Persisted JSON must contain both characters' records.");

            var techTop = ModelLibrary.ListLeaderboard(CharacterKind.Technyong);
            var humanTop = ModelLibrary.ListLeaderboard(CharacterKind.Human);
            var allTop = ModelLibrary.ListLeaderboard();

            Assert(techTop.Count == 5, $"Technyong leaderboard must keep 5 entries, got {techTop.Count}.");
            Assert(humanTop.Count == 5, $"Human leaderboard must keep 5 entries, got {humanTop.Count}.");
            Assert(allTop.Count == 10, $"Combined leaderboard must keep 10 entries (5+5), got {allTop.Count}.");

            float[] expectedTech = { 9.4f, 11.2f, 13.1f, 15.8f, 18.0f };
            float[] expectedHuman = { 8.8f, 12.0f, 14.5f, 19.2f, 21.0f };
            for (int i = 0; i < 5; i++)
            {
                Assert(techTop[i].character == CharacterKind.Technyong && Mathf.Abs(techTop[i].timeSeconds - expectedTech[i]) < 1e-3f,
                    $"Technyong rank {i + 1} expected {expectedTech[i]}s, got {techTop[i].timeSeconds}s.");
                Assert(humanTop[i].character == CharacterKind.Human && Mathf.Abs(humanTop[i].timeSeconds - expectedHuman[i]) < 1e-3f,
                    $"Human rank {i + 1} expected {expectedHuman[i]}s, got {humanTop[i].timeSeconds}s.");
            }

            // 스냅샷 복원 및 통합 저장소 [리더보드] 항목 연동 확인
            var techSnap = ModelLibrary.LoadLeaderboardSnapshot(techTop[0].id);
            var humanSnap = ModelLibrary.LoadLeaderboardSnapshot(humanTop[0].id);
            Assert(techSnap != null && techSnap.hasWalkModel && ArraysEqual(techSnap.walkModel.weights, techWalk.weights),
                "Technyong leaderboard snapshot restoration failed.");
            Assert(humanSnap != null && humanSnap.hasWalkModel && ArraysEqual(humanSnap.walkModel.weights, humanWalk.weights),
                "Human leaderboard snapshot restoration failed.");

            var unifiedTechWalk = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Walk, CharacterKind.Technyong);
            var unifiedHumanWalk = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Walk, CharacterKind.Human);
            var unifiedNav = ModelLibrary.ListUnifiedNavigationEntries();
            Assert(unifiedTechWalk.FindAll(e => e.kind == SavedEntryKind.Leaderboard).Count == 5,
                "Unified Technyong walk list must include all 5 Technyong leaderboard entries.");
            Assert(unifiedHumanWalk.FindAll(e => e.kind == SavedEntryKind.Leaderboard).Count == 5,
                "Unified Human walk list must include all 5 Human leaderboard entries.");
            Assert(unifiedNav.FindAll(e => e.kind == SavedEntryKind.Leaderboard).Count == 10,
                "Unified navigation list must include all 10 leaderboard entries (5+5).");

            // 4. 캐릭터별 독립 삭제 검증
            string delTechId = techTop[0].id;
            Assert(ModelLibrary.DeleteLeaderboardEntry(delTechId), "DeleteLeaderboardEntry(Technyong) failed.");
            Assert(ModelLibrary.ListLeaderboard(CharacterKind.Technyong).Count == 4, "Technyong count must drop to 4.");
            Assert(ModelLibrary.ListLeaderboard(CharacterKind.Human).Count == 5, "Deleting Technyong entry must not affect Human count.");
            Assert(ModelLibrary.LoadLeaderboardSnapshot(delTechId) == null, "Deleted Technyong snapshot must be removed.");

            string delHumanId = humanTop[0].id;
            Assert(ModelLibrary.DeleteLeaderboardEntry(delHumanId), "DeleteLeaderboardEntry(Human) failed.");
            Assert(ModelLibrary.ListLeaderboard(CharacterKind.Human).Count == 4, "Human count must drop to 4.");
            Assert(ModelLibrary.ListLeaderboard(CharacterKind.Technyong).Count == 4, "Deleting Human entry must not affect Technyong count.");
            Assert(ModelLibrary.ListLeaderboard().Count == 8, "Combined count must be 8 after deleting one from each character.");
            Assert(ModelLibrary.LoadLeaderboardSnapshot(delHumanId) == null, "Deleted Human snapshot must be removed.");
        }
        finally
        {
            foreach (var e in ModelLibrary.ListLeaderboard()) ModelLibrary.DeleteLeaderboardEntry(e.id);
            foreach (var b in backupEntries)
                ModelLibrary.SaveLeaderboardEntry(b.recordName, b, backupSnaps.TryGetValue(b.id, out var s) ? s : new LeaderboardSnapshot(), out _, out _);
        }
    }

    static void TestIndividualCategoryReset()
    {
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_UnitTestBackup_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            var techWalk = new MotorModel
            {
                version = 3, task = MotorTask.Walk, character = CharacterKind.Technyong,
                rig = MotorRig.LayoutFor(CharacterKind.Technyong),
                environment = MotorModel.EnvironmentFor(MotorTask.Walk, CharacterKind.Technyong),
                completedPairs = 8, observations = MotorPolicy.Features, actions = MotorPolicy.Outputs,
                weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Technyong)
            };
            var techJump = new MotorModel
            {
                version = 3, task = MotorTask.Jump, character = CharacterKind.Technyong,
                rig = MotorRig.LayoutFor(CharacterKind.Technyong),
                environment = MotorModel.EnvironmentFor(MotorTask.Jump, CharacterKind.Technyong),
                completedPairs = 9, observations = MotorPolicy.Features, actions = MotorPolicy.Outputs,
                weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Jump, CharacterKind.Technyong)
            };
            var course1 = RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(0));
            var navModel = TrainQuickNavModel(course1, LearningMethod.Dqn, 16, 955);

            // 1) 5개 카테고리 모두 데이터 채우기
            var techLbIds = new List<string>();
            var humanLbIds = new List<string>();
            for (int i = 0; i < 2; i++)
            {
                var te = new LeaderboardEntry
                {
                    timeSeconds = 10f + i, distance = 15f, collisions = 0, jumpSummary = "성공",
                    character = CharacterKind.Technyong, courseName = "추천 코스 1 (기본)",
                    walkLabel = "걷기", jumpLabel = "점프", navLabel = "A*", hasWalkModel = true
                };
                Assert(ModelLibrary.SaveLeaderboardEntry($"ResetTechLb_{i}", te,
                    new LeaderboardSnapshot { hasWalkModel = true, walkModel = techWalk }, out _, out _),
                    "Failed to seed Technyong leaderboard.");
                techLbIds.Add(te.id);

                var he = new LeaderboardEntry
                {
                    timeSeconds = 11f + i, distance = 15f, collisions = 0, jumpSummary = "성공",
                    character = CharacterKind.Human, courseName = "추천 코스 1 (기본)",
                    walkLabel = "걷기", jumpLabel = "점프", navLabel = "A*", hasNavModel = true
                };
                Assert(ModelLibrary.SaveLeaderboardEntry($"ResetHumanLb_{i}", he,
                    new LeaderboardSnapshot { hasNavModel = true, navModel = navModel }, out _, out _),
                    "Failed to seed Human leaderboard.");
                humanLbIds.Add(he.id);
            }

            // 걷기: 모델 1 + 설정 1 + 레거시 설정 파일 1
            ModelLibrary.SaveMotorModel("ResetWalkModel", MotorTask.Walk, CharacterKind.Technyong, techWalk, true, out _);
            ModelLibrary.SaveMotorSettingsEntry("ResetWalkSet", MotorTask.Walk, CharacterKind.Human,
                MotorSettings.Recommended(MotorTask.Walk, CharacterKind.Human), new Vector2(5f, 7f), false, null, true, out _);
            DataFiles.Save("settings-Walk-Technyong", MotorSettings.Recommended(MotorTask.Walk, CharacterKind.Technyong));

            // 점프: 모델 1 + 설정 1 + 레거시 설정 파일 1
            ModelLibrary.SaveMotorModel("ResetJumpModel", MotorTask.Jump, CharacterKind.Technyong, techJump, true, out _);
            ModelLibrary.SaveMotorSettingsEntry("ResetJumpSet", MotorTask.Jump, CharacterKind.Human,
                MotorSettings.Recommended(MotorTask.Jump, CharacterKind.Human), Vector2.zero, false, null, true, out _);
            DataFiles.Save("settings-Jump-Human", MotorSettings.Recommended(MotorTask.Jump, CharacterKind.Human));

            // 길찾기: 모델 1 + 설정 1 + 레거시 dqn-model.json + settings-navigation.json
            ModelLibrary.SaveNavigationModel("ResetNavModel", navModel, course1, true, out _);
            ModelLibrary.SaveNavigationSettingsEntry("ResetNavSet",
                new SimulationView.NavigationPreferences { usesLearning = true, learning = LearningMethod.Reinforce },
                null, course1, true, out _);
            DataFiles.Save("dqn-model", navModel);
            DataFiles.Save("settings-navigation", new SimulationView.NavigationPreferences { usesLearning = true, learning = LearningMethod.Dqn });

            Assert(ModelLibrary.CountSavedData(ResetDataCategory.LeaderboardTechnyong) == 2, "Initial Technyong LB count must be 2.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.LeaderboardHuman) == 2, "Initial Human LB count must be 2.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Walk) == 3, $"Initial Walk count must be 3, got {ModelLibrary.CountSavedData(ResetDataCategory.Walk)}.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Jump) == 3, $"Initial Jump count must be 3, got {ModelLibrary.CountSavedData(ResetDataCategory.Jump)}.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Navigation) == 4, $"Initial Nav count must be 4, got {ModelLibrary.CountSavedData(ResetDataCategory.Navigation)}.");

            // 2) ① 리더보드(테크뇽)만 초기화 -> 나머지 4개 유지
            Assert(ModelLibrary.ClearCategory(ResetDataCategory.LeaderboardTechnyong) == 2, "Clear Technyong LB must remove 2.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.LeaderboardTechnyong) == 0, "Technyong LB must be empty.");
            foreach (string id in techLbIds)
                Assert(ModelLibrary.LoadLeaderboardSnapshot(id) == null, "Technyong LB snapshot must be deleted.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.LeaderboardHuman) == 2, "Human LB must stay intact.");
            Assert(ModelLibrary.LoadLeaderboardSnapshot(humanLbIds[0]) != null, "Human LB snapshot must stay intact.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Walk) == 3, "Walk must stay intact.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Jump) == 3, "Jump must stay intact.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Navigation) == 4, "Navigation must stay intact.");

            // 3) ② 리더보드(사람)만 초기화 -> 나머지 3개 유지
            Assert(ModelLibrary.ClearCategory(ResetDataCategory.LeaderboardHuman) == 2, "Clear Human LB must remove 2.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.LeaderboardHuman) == 0, "Human LB must be empty.");
            foreach (string id in humanLbIds)
                Assert(ModelLibrary.LoadLeaderboardSnapshot(id) == null, "Human LB snapshot must be deleted.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Walk) == 3, "Walk must still stay intact.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Jump) == 3, "Jump must still stay intact.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Navigation) == 4, "Navigation must still stay intact.");

            // 4) ③ 걷기만 초기화 -> 레거시 포함 전체 삭제, 점프·길찾기 유지
            Assert(ModelLibrary.ClearCategory(ResetDataCategory.Walk) == 3, "Clear Walk must remove 3.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Walk) == 0, "Walk must be empty.");
            Assert(!DataFiles.Exists("walk-model-technyong") && !DataFiles.Exists("settings-Walk-Technyong"),
                "Walk legacy files must be deleted.");
            Assert(ModelLibrary.ListMotorModels(MotorTask.Walk, CharacterKind.Technyong).Count == 0, "Walk models list must be empty.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Jump) == 3 && DataFiles.Exists("jump-model-technyong") && DataFiles.Exists("settings-Jump-Human"),
                "Jump data & legacy files must stay intact after clearing Walk.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Navigation) == 4 && DataFiles.Exists("navigation-model") && DataFiles.Exists("dqn-model"),
                "Navigation data & legacy files must stay intact after clearing Walk.");

            // 5) ④ 점프만 초기화 -> 레거시 포함 전체 삭제, 길찾기 유지
            Assert(ModelLibrary.ClearCategory(ResetDataCategory.Jump) == 3, "Clear Jump must remove 3.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Jump) == 0, "Jump must be empty.");
            Assert(!DataFiles.Exists("jump-model-technyong") && !DataFiles.Exists("settings-Jump-Human"),
                "Jump legacy files must be deleted.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Navigation) == 4 && DataFiles.Exists("navigation-model") && DataFiles.Exists("dqn-model") && DataFiles.Exists("settings-navigation"),
                "Navigation data must stay intact after clearing Jump.");

            // 6) ⑤ 길찾기만 초기화 -> 레거시 포함 전체 삭제
            Assert(ModelLibrary.ClearCategory(ResetDataCategory.Navigation) == 4, "Clear Navigation must remove 4.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Navigation) == 0, "Navigation must be empty.");
            Assert(!DataFiles.Exists("navigation-model") && !DataFiles.Exists("dqn-model") && !DataFiles.Exists("settings-navigation"),
                "Navigation legacy files must be deleted.");
            Assert(ModelLibrary.ListNavigationModels().Count == 0, "Navigation models list must be empty.");

            // 7) 디스크 재조회(앱 재시작 시뮬레이션) 후에도 5개 카테고리 모두 0건 유지
            foreach (ResetDataCategory cat in Enum.GetValues(typeof(ResetDataCategory)))
                Assert(ModelLibrary.CountSavedData(cat) == 0, $"After restart reload, {cat} must remain 0.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestNamedMapsAndReset()
    {
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_MapTestBackup_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            var navMap = RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(0));
            var courseMap = RunningCourse.CreateMap(1);

            // 1. 레거시 단일 파일(map.json / course-map.json) 하위 호환 목록 표시 확인
            DataFiles.Save("map", MapData.Capture(navMap));
            DataFiles.Save("course-map", MapData.Capture(courseMap));
            var legacyList = ModelLibrary.ListSavedMaps();
            Assert(legacyList.Count == 2 && legacyList.TrueForAll(e => e.isLegacy),
                $"Legacy maps must appear in list (expected 2, got {legacyList.Count}).");
            Assert(ModelLibrary.LoadSavedMap(legacyList[0]).MapKey() == navMap.MapKey() ||
                   ModelLibrary.LoadSavedMap(legacyList[1]).MapKey() == navMap.MapKey(),
                "Legacy nav map restore failed.");

            // 2. 이름 기반 다중 저장 + 중복 자동 번호 + 덮어쓰기 + 출처/장애물/허들 메타데이터 검증
            var eNav1 = ModelLibrary.SaveMapEntry("내_길찾기맵", MapOriginKind.Navigation, navMap, overwrite: true, out string n1);
            Assert(n1 == "내_길찾기맵" && eNav1.SourceTag == "[길찾기]" && eNav1.hurdleCount == 0 && eNav1.width == navMap.Width && eNav1.depth == navMap.Depth,
                "Saved nav map metadata mismatch.");

            var eNav2 = ModelLibrary.SaveMapEntry("내_길찾기맵", MapOriginKind.Navigation, ContinuousMap.ExampleMaze(), overwrite: false, out string n2);
            Assert(n2 != "내_길찾기맵" && n2.StartsWith("내_길찾기맵"), "Duplicate map auto-numbering failed: " + n2);

            var eCourse = ModelLibrary.SaveMapEntry("갈림길_허들코스", MapOriginKind.Course, courseMap, overwrite: true, out string nc);
            Assert(nc == "갈림길_허들코스" && eCourse.SourceTag == "[코스]" && eCourse.hurdleCount >= 1 && eCourse.obstacleCount == courseMap.Obstacles.Count,
                "Saved course map metadata mismatch.");

            var list = ModelLibrary.ListSavedMaps();
            Assert(list.Count == 3 && ModelLibrary.CountSavedData(ResetDataCategory.Maps) == 3,
                $"Expected 3 saved maps, got list={list.Count}, count={ModelLibrary.CountSavedData(ResetDataCategory.Maps)}.");

            var restoredCourse = ModelLibrary.LoadSavedMap(eCourse);
            Assert(restoredCourse.MapKey() == courseMap.MapKey(), "Restored course map key mismatch.");

            // 길찾기용 허들 제외 변환 검증
            var strippedForNav = RunningCourse.MapWithoutHurdles(restoredCourse);
            foreach (var obs in strippedForNav.Obstacles)
                Assert(obs.Kind != ObstacleKind.Hurdle, "MapWithoutHurdles must remove all hurdles for navigation.");

            // 3. 단건 삭제 즉시 반영
            Assert(ModelLibrary.DeleteSavedMapEntry(eNav2), "DeleteSavedMapEntry failed.");
            Assert(ModelLibrary.ListSavedMaps().Count == 2 && !ModelLibrary.MapNameExists(n2),
                "Deleted map must disappear immediately.");

            // 4. 타 카테고리(걷기 모델)와 공존 상태에서 Maps 개별 초기화 -> 맵만 삭제되고 걷기 유지
            var walkM = new MotorModel
            {
                version = 3, task = MotorTask.Walk, character = CharacterKind.Technyong,
                rig = MotorRig.LayoutFor(CharacterKind.Technyong),
                environment = MotorModel.EnvironmentFor(MotorTask.Walk, CharacterKind.Technyong),
                completedPairs = 4, observations = MotorPolicy.Features, actions = MotorPolicy.Outputs,
                weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Technyong)
            };
            ModelLibrary.SaveMotorModel("KeepWalkDuringMapReset", MotorTask.Walk, CharacterKind.Technyong, walkM, true, out _);
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Walk) == 1, "Walk seed count mismatch.");

            int cleared = ModelLibrary.ClearCategory(ResetDataCategory.Maps);
            Assert(cleared == 2, $"ClearCategory(Maps) expected 2, got {cleared}.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Maps) == 0 && ModelLibrary.ListSavedMaps().Count == 0,
                "Maps must be completely empty after ClearCategory(Maps).");
            Assert(!DataFiles.Exists("map") && !DataFiles.Exists("course-map"),
                "Legacy map.json and course-map.json must be removed on map reset.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Walk) == 1,
                "Clearing Maps must not affect Walk saved data.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestLeaderboardMapSnapshot()
    {
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_LbMapTest_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            // 1. 커스텀 14x18 코스 맵(벽 + 낮은 허들 포함)을 리더보드 스냅샷과 함께 저장
            var customCourse = new ContinuousMap(14, 18);
            Assert(customCourse.TryEndpoint(new Vector2(7f, 2f), true, out _), "Custom start failed.");
            Assert(customCourse.TryEndpoint(new Vector2(7f, 16f), false, out _), "Custom goal failed.");
            Assert(customCourse.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(4.5f, 7f), 0f, 1.2f), out _), "Custom wall failed.");
            Assert(customCourse.TryObstacle(-1, new MapObstacle(ObstacleKind.Hurdle, new Vector2(7f, 11f), 0f, 1f), out _), "Custom hurdle failed.");

            var lbEntry = new LeaderboardEntry
            {
                timeSeconds = 18.4f, distance = 16.2f, collisions = 0, jumpSummary = "성공",
                character = CharacterKind.Technyong, courseName = "커스텀 코스 (14×18)",
                walkLabel = "기본 추천 버전", jumpLabel = "기본 추천 버전", navLabel = "일반 탐색 (A*)"
            };
            var lbSnap = new LeaderboardSnapshot
            {
                hasCourseMap = true,
                courseMap = MapData.Capture(customCourse),
                courseTimeLimit = 90f
            };
            Assert(ModelLibrary.SaveLeaderboardEntry("커스텀맵_1위", lbEntry, lbSnap, out int rank, out _) && rank == 1,
                "Saving leaderboard entry with custom course map failed.");

            // 구버전 스냅샷(맵 미포함) 하위 호환 항목도 함께 저장
            var legacyLbEntry = new LeaderboardEntry
            {
                timeSeconds = 22.0f, distance = 15.0f, collisions = 0, jumpSummary = "성공",
                character = CharacterKind.Human, courseName = "추천 코스 1 (기본)",
                walkLabel = "기본 추천 버전", jumpLabel = "기본 추천 버전", navLabel = "일반 탐색 (A*)"
            };
            Assert(ModelLibrary.SaveLeaderboardEntry("구버전_맵없음", legacyLbEntry, new LeaderboardSnapshot { hasCourseMap = false }, out _, out _),
                "Saving legacy leaderboard snapshot without map failed.");

            // 2. 디스크 재조회(앱 재시작 시뮬레이션): 최종 코스 원본 맵 복원 & 길찾기 허들 제외 맵 복원
            var reloadedSnap = ModelLibrary.LoadLeaderboardSnapshot(lbEntry.id);
            Assert(reloadedSnap != null && reloadedSnap.hasCourseMap && Mathf.Abs(reloadedSnap.courseTimeLimit - 90f) < 1e-3f,
                "Reloaded leaderboard snapshot missing courseMap or courseTimeLimit.");
            Assert(ModelLibrary.TryLoadLeaderboardMap(lbEntry.id, out var restoredCourseMap),
                "TryLoadLeaderboardMap failed for saved custom map.");
            Assert(restoredCourseMap.MapKey() == customCourse.MapKey() && restoredCourseMap.Width == 14 && restoredCourseMap.Depth == 18,
                "Restored custom course map key/dimensions mismatch.");

            int courseHurdles = 0;
            foreach (var o in restoredCourseMap.Obstacles)
                if (o.Kind == ObstacleKind.Hurdle) courseHurdles++;
            Assert(courseHurdles == 1, "Restored course map must keep original hurdle.");

            var strippedNavMap = RunningCourse.MapWithoutHurdles(restoredCourseMap);
            Assert(strippedNavMap.Width == 14 && strippedNavMap.Depth == 18 && strippedNavMap.Obstacles.Count == 1,
                "Navigation map stripped from leaderboard must keep wall and remove hurdle.");
            foreach (var o in strippedNavMap.Obstacles)
                Assert(o.Kind != ObstacleKind.Hurdle, "Stripped navigation map must have 0 hurdles.");

            // 구버전 스냅샷(맵 없음)은 예외 없이 false 반환
            Assert(!ModelLibrary.TryLoadLeaderboardMap(legacyLbEntry.id, out var legacyOut) && legacyOut == null,
                "Legacy leaderboard entry without courseMap must return false safely.");

            // 3. 통합 맵 목록(includeLeaderboard: true)에 [리더보드 · 테크뇽] 표시 & 삭제/맵초기화 보호 확인
            var unifiedMaps = ModelLibrary.ListSavedMaps(includeLeaderboard: true);
            Assert(unifiedMaps.Count == 1 && unifiedMaps[0].IsLeaderboard &&
                   unifiedMaps[0].SourceTag == "[리더보드 · 테크뇽]" && unifiedMaps[0].name == "커스텀맵_1위" &&
                   unifiedMaps[0].width == 14 && unifiedMaps[0].depth == 18 && unifiedMaps[0].hurdleCount == 1,
                "Unified map list must surface leaderboard map with '[리더보드 · 테크뇽]' tag and exact metadata.");
            Assert(ModelLibrary.LoadSavedMap(unifiedMaps[0]).MapKey() == customCourse.MapKey(),
                "LoadSavedMap on leaderboard entry must restore exact course map.");
            Assert(!ModelLibrary.DeleteSavedMapEntry(unifiedMaps[0]),
                "DeleteSavedMapEntry must refuse deleting leaderboard map entries.");
            Assert(ModelLibrary.CountSavedData(ResetDataCategory.Maps) == 0 && ModelLibrary.ClearMapsCategory() == 0,
                "Map-only reset must not count or delete leaderboard maps.");
            Assert(ModelLibrary.ListLeaderboard(CharacterKind.Technyong).Count == 1,
                "Leaderboard entry must remain intact after map reset.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestNavigationMapSnapshotRoundTrip()
    {
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_NavMapTest_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            // 1. 커스텀 11x13 길찾기 맵 생성 (장애물 2개 배치)
            var customMap = new ContinuousMap(11, 13);
            Assert(customMap.TryEndpoint(new Vector2(2f, 2f), true, out _), "Custom start failed.");
            Assert(customMap.TryEndpoint(new Vector2(9f, 11f), false, out _), "Custom goal failed.");
            Assert(customMap.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(4.5f, 6.5f), 0f, 1.1f), out _), "Wall 1 failed.");
            Assert(customMap.TryObstacle(-1, new MapObstacle(ObstacleKind.Crate, new Vector2(7.5f, 4.5f), 20f, 1.0f), out _), "Crate 1 failed.");

            // 2. Q-learning / DQN / REINFORCE 모델 학습 후 커스텀 맵과 함께 저장 + 수동 설정 저장
            foreach (LearningMethod method in Enum.GetValues(typeof(LearningMethod)))
            {
                int eps = method == LearningMethod.QLearning ? 220 : 90;
                var trained = TrainQuickNavModel(customMap, method, eps, 610 + (int)method * 19);
                trained.hasSettings = true;
                trained.savedSettings = new SimulationView.NavigationPreferences
                {
                    usesLearning = true,
                    learning = method,
                    values = new[] { "30", "-2.5", "-0.04", eps.ToString(), "180", "0.45", "1", "0.02", "0.993", "3" }
                };
                ModelLibrary.SaveNavigationModel($"NavWithMap_{method}", trained, customMap, true, out string savedName);
                Assert(savedName == $"NavWithMap_{method}", "Saved nav model name mismatch.");
            }

            ModelLibrary.SaveNavigationSettingsEntry("NavSetWithMap",
                new SimulationView.NavigationPreferences
                {
                    usesLearning = true,
                    learning = LearningMethod.Dqn,
                    values = new[] { "35", "-2.2", "-0.03", "300", "200", "0.009", "1", "0.01", "0.994", "3" }
                },
                null, customMap, true, out _);

            // 3. 구버전 맵 미포함 항목 하위 호환 확인
            var legacyNoMap = TrainQuickNavModel(RunningCourse.MapWithoutHurdles(RunningCourse.CreateMap(0)), LearningMethod.Dqn, 20, 777);
            legacyNoMap.hasSavedMap = false;
            legacyNoMap.savedMap = null;
            ModelLibrary.SaveNavigationModel("LegacyNoMapNav", legacyNoMap, null, true, out _);

            // 4. 앱 재시작 시뮬레이션(디스크 재조회): 모든 저장 항목에서 모델·설정·커스텀 맵 복원 및 즉시 시연 성공
            var entries = ModelLibrary.ListUnifiedNavigationEntries();
            Assert(entries.Count == 5, $"Expected 5 saved navigation entries, got {entries.Count}.");

            foreach (LearningMethod method in Enum.GetValues(typeof(LearningMethod)))
            {
                var entry = entries.Find(e => e.name == $"NavWithMap_{method}");
                Assert(entry != null, $"Missing saved entry NavWithMap_{method}.");
                var bundle = ModelLibrary.LoadNavigationBundle(entry);
                Assert(bundle.HasTrainedPolicy() && bundle.HasValidSettings() && bundle.savedSettings.learning == method,
                    $"Restored bundle metadata invalid for {method}.");
                Assert(bundle.TryRestoreSavedMap(out var restoredMap),
                    $"Saved MapData missing for {method}.");
                Assert(restoredMap.MapKey() == customMap.MapKey() && restoredMap.Width == 11 && restoredMap.Depth == 13,
                    $"Restored custom map mismatch for {method}.");
                Assert(bundle.TryRoute(restoredMap, out var route, out string routeErr) && route.Count >= 2,
                    $"Immediate demo TryRoute failed on restored custom map for {method}: {routeErr}");
            }

            var setEntry = entries.Find(e => e.name == "NavSetWithMap");
            var setBundle = ModelLibrary.LoadNavigationBundle(setEntry);
            Assert(setBundle.HasValidSettings() && !setBundle.HasTrainedPolicy() &&
                   setBundle.TryRestoreSavedMap(out var setRestoredMap) && setRestoredMap.MapKey() == customMap.MapKey(),
                "Manual navigation settings entry must restore saved custom map.");

            var legacyEntry = entries.Find(e => e.name == "LegacyNoMapNav");
            var legacyBundle = ModelLibrary.LoadNavigationBundle(legacyEntry);
            Assert(!legacyBundle.TryRestoreSavedMap(out var nullMap) && nullMap == null,
                "Legacy navigation entry without MapData must return false safely.");

            // 5. 통합 맵 목록에 [길찾기 AI] 출처로 노출되고 맵 삭제 보호 + 길찾기 초기화 시 함께 삭제 검증
            var unifiedMaps = ModelLibrary.ListSavedMaps(includeLeaderboard: true);
            var navModelMaps = unifiedMaps.FindAll(m => m.IsNavigationModelMap);
            Assert(navModelMaps.Count == 4, $"Expected 4 [길찾기 AI] maps in unified map list, got {navModelMaps.Count}.");
            Assert(navModelMaps[0].SourceTag == "[길찾기 AI]" && navModelMaps[0].IsReadOnlySource,
                "Navigation model map entry must have '[길찾기 AI]' tag and read-only protection.");
            Assert(!ModelLibrary.DeleteSavedMapEntry(navModelMaps[0]),
                "DeleteSavedMapEntry must refuse deleting [길찾기 AI] map entries.");
            Assert(ModelLibrary.LoadSavedMap(navModelMaps[0]).MapKey() == customMap.MapKey(),
                "LoadSavedMap on [길찾기 AI] entry must restore exact custom map.");

            Assert(ModelLibrary.ClearNavigationCategory() == 5, "ClearNavigationCategory must delete all 5 navigation items.");
            Assert(ModelLibrary.ListSavedMaps(includeLeaderboard: true).FindAll(m => m.IsNavigationModelMap).Count == 0,
                "Clearing Navigation category must also remove all bundled [길찾기 AI] maps.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestLeaderboardEvictionAndBackup()
    {
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_LbEvictTest_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            var customCourse = new ContinuousMap(11, 13);
            Assert(customCourse.TryEndpoint(new Vector2(2f, 2f), true, out _), "Custom course start failed.");
            Assert(customCourse.TryEndpoint(new Vector2(9f, 11f), false, out _), "Custom course goal failed.");
            Assert(customCourse.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(5f, 6f), 0f, 1f), out _), "Wall failed.");
            Assert(customCourse.TryObstacle(-1, new MapObstacle(ObstacleKind.Hurdle, new Vector2(7f, 8f), 0f, 1f), out _), "Hurdle failed.");

            var walkModel = new MotorModel
            {
                version = 3,
                task = MotorTask.Walk,
                character = CharacterKind.Technyong,
                rig = MotorRig.LayoutFor(CharacterKind.Technyong),
                environment = MotorModel.EnvironmentFor(MotorTask.Walk, CharacterKind.Technyong),
                completedPairs = 15,
                observations = MotorPolicy.Features,
                actions = MotorPolicy.Outputs,
                weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Technyong)
            };
            var jumpModel = new MotorModel
            {
                version = 3,
                task = MotorTask.Jump,
                character = CharacterKind.Technyong,
                rig = MotorRig.LayoutFor(CharacterKind.Technyong),
                environment = MotorModel.EnvironmentFor(MotorTask.Jump, CharacterKind.Technyong),
                completedPairs = 12,
                observations = MotorPolicy.Features,
                actions = MotorPolicy.Outputs,
                weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Jump, CharacterKind.Technyong)
            };
            var openCourse = RunningCourse.MapWithoutHurdles(customCourse);
            var navModel = TrainQuickNavModel(openCourse, LearningMethod.Dqn, 16, 404);

            LeaderboardEntry MakeEntry(float time, CourseNavMode navMode = CourseNavMode.LearnedAi) => new LeaderboardEntry
            {
                character = CharacterKind.Technyong,
                courseName = "사용자 코스 (11×13)",
                timeSeconds = time,
                distance = 14.2f,
                collisions = 0,
                jumpSummary = "성공",
                walkLabel = "사용자 학습 모델",
                jumpLabel = "사용자 학습 모델",
                navLabel = navMode == CourseNavMode.LearnedAi ? "학습 AI · DQN" : "일반 탐색 · A*",
                walkSource = MotorSource.Learned,
                jumpSource = MotorSource.Learned,
                navMode = navMode,
                hasWalkModel = true,
                hasJumpModel = true,
                hasNavModel = navMode == CourseNavMode.LearnedAi
            };

            // 1. 4개만 있을 때는 밀려나는 항목 없음
            float[] seedTimes = { 10.5f, 12.0f, 14.0f, 16.0f };
            for (int i = 0; i < seedTimes.Length; i++)
            {
                Assert(ModelLibrary.SaveLeaderboardEntry($"Rank_{i + 1}", MakeEntry(seedTimes[i]), new LeaderboardSnapshot(), out _, out _),
                    $"Seed rank {i + 1} failed.");
            }
            Assert(!ModelLibrary.TryGetEvictedLeaderboardEntry(MakeEntry(9.0f), out _),
                "With fewer than 5 entries, TryGetEvictedLeaderboardEntry must return false.");

            // 2. 5위 기록(Rank5_Victim, 18.0초)에 모델 3종 + 11×13 코스 맵 스냅샷 등록
            var victimEntry = MakeEntry(18.0f);
            var victimSnap = new LeaderboardSnapshot
            {
                hasWalkModel = true,
                walkModel = walkModel,
                hasJumpModel = true,
                jumpModel = jumpModel,
                hasNavModel = true,
                navModel = navModel,
                hasCourseMap = true,
                courseMap = MapData.Capture(customCourse),
                courseTimeLimit = 75f
            };
            Assert(ModelLibrary.SaveLeaderboardEntry("Rank5_Victim", victimEntry, victimSnap, out int r5, out _) && r5 == 5,
                "Rank5_Victim should register at rank 5.");

            // 3. 느린 6번째 기록(25.0초)은 밀려남 없음
            Assert(!ModelLibrary.TryGetEvictedLeaderboardEntry(MakeEntry(25.0f), out _),
                "Slower 6th candidate must not report an evicted entry.");

            // 4. 빠른 6번째 기록(9.5초)은 5위 Rank5_Victim을 밀어내는 것으로 감지
            var fasterCandidate = MakeEntry(9.5f);
            Assert(ModelLibrary.TryGetEvictedLeaderboardEntry(fasterCandidate, out var evicted) &&
                   evicted != null && evicted.recordName == "Rank5_Victim",
                "Faster 6th candidate must identify Rank5_Victim as evicted 5th entry.");

            // 5. '저장 후 등록' 흐름: 밀려나는 5위 백업 후 새 기록 등록
            var evictedSnap = ModelLibrary.LoadLeaderboardSnapshot(evicted.id);
            Assert(ModelLibrary.ExportLeaderboardEntryToLibrary(evicted.recordName, evicted, evictedSnap, out string backupSummary),
                $"ExportLeaderboardEntryToLibrary failed: {backupSummary}");
            Assert(backupSummary.Contains("걷기 모델") && backupSummary.Contains("점프 모델") &&
                   backupSummary.Contains("길찾기 모델") && backupSummary.Contains("코스 맵"),
                $"Backup summary missing expected items: {backupSummary}");

            Assert(ModelLibrary.SaveLeaderboardEntry("New_Rank1_Fast", fasterCandidate, new LeaderboardSnapshot(), out int newRank, out _) &&
                   newRank == 1, "New faster record must register at rank 1.");

            // 6. 리더보드에서 Rank5_Victim 제거 + 일반 저장소에 독립 백업 확인
            var top5 = ModelLibrary.ListLeaderboard(CharacterKind.Technyong);
            Assert(top5.Count == 5 && top5[0].recordName == "New_Rank1_Fast" &&
                   !top5.Exists(e => e.recordName == "Rank5_Victim"),
                "Leaderboard must contain New_Rank1_Fast at #1 and no longer contain Rank5_Victim.");
            Assert(ModelLibrary.LoadLeaderboardSnapshot(evicted.id) == null,
                "Evicted leaderboard snapshot file must be cleaned up.");

            var backedWalk = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Walk, CharacterKind.Technyong)
                .Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == "Rank5_Victim");
            var backedJump = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Jump, CharacterKind.Technyong)
                .Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == "Rank5_Victim");
            var backedNav = ModelLibrary.ListUnifiedNavigationEntries(requireTrainedModel: true)
                .Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == "Rank5_Victim");
            var backedMap = ModelLibrary.ListSavedMaps(includeLeaderboard: false)
                .Find(m => m.origin == MapOriginKind.Course && m.name == "Rank5_Victim");

            Assert(backedWalk != null && ArraysEqual(ModelLibrary.LoadMotorModel(backedWalk, MotorTask.Walk, CharacterKind.Technyong).weights, walkModel.weights),
                "Backed-up Walk model missing or corrupted.");
            Assert(backedJump != null && ArraysEqual(ModelLibrary.LoadMotorModel(backedJump, MotorTask.Jump, CharacterKind.Technyong).weights, jumpModel.weights),
                "Backed-up Jump model missing or corrupted.");
            Assert(backedNav != null && ModelLibrary.LoadNavigationModel(backedNav).HasTrainedPolicy(),
                "Backed-up Navigation model missing or invalid.");
            Assert(backedMap != null && ModelLibrary.LoadSavedMap(backedMap).MapKey() == customCourse.MapKey(),
                "Backed-up Course map missing or mismatched.");

            // 7. 기본 추천 버전 + 일반 탐색만 사용한 기록(구버전 빈 걷기/점프 스냅샷 포함)도 걷기·점프·코스 맵 모두 안전하게 내보내기
            var preparedEntry = new LeaderboardEntry
            {
                character = CharacterKind.Human,
                courseName = "사용자 코스 (11×13)",
                timeSeconds = 20.0f,
                walkSource = MotorSource.Prepared,
                jumpSource = MotorSource.Prepared,
                navMode = CourseNavMode.Classical
            };
            var preparedLegacySnap = new LeaderboardSnapshot
            {
                hasCourseMap = true,
                courseMap = MapData.Capture(customCourse)
            };
            Assert(ModelLibrary.ExportLeaderboardEntryToLibrary("DefaultOnly_Full", preparedEntry, preparedLegacySnap, out string prepMsg),
                $"Prepared-only export should save walk, jump, and course map: {prepMsg}");
            Assert(prepMsg.Contains("걷기 모델") && prepMsg.Contains("점프 모델") &&
                   prepMsg.Contains("코스 맵") && !prepMsg.Contains("길찾기"),
                $"Prepared-only export summary unexpected: {prepMsg}");
            var prepWalk = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Walk, CharacterKind.Human)
                .Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == "DefaultOnly_Full");
            var prepJump = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Jump, CharacterKind.Human)
                .Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == "DefaultOnly_Full");
            Assert(prepWalk != null && ModelLibrary.LoadMotorModel(prepWalk, MotorTask.Walk, CharacterKind.Human).HasValidSettings(MotorTask.Walk, CharacterKind.Human),
                "Prepared export must save loadable Human Walk model with valid settings.");
            Assert(prepJump != null && ModelLibrary.LoadMotorModel(prepJump, MotorTask.Jump, CharacterKind.Human).HasValidSettings(MotorTask.Jump, CharacterKind.Human),
                "Prepared export must save loadable Human Jump model with valid settings.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestLeaderboardExportSurvivesReset()
    {
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_LbExportSurvive_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            var customCourse = new ContinuousMap(12, 10);
            Assert(customCourse.TryEndpoint(new Vector2(2f, 2f), true, out _), "Start failed.");
            Assert(customCourse.TryEndpoint(new Vector2(10f, 8f), false, out _), "Goal failed.");
            Assert(customCourse.TryObstacle(-1, new MapObstacle(ObstacleKind.Crate, new Vector2(6f, 5f), 0f, 1f), out _), "Crate failed.");
            Assert(customCourse.TryObstacle(-1, new MapObstacle(ObstacleKind.Hurdle, new Vector2(8f, 6f), 0f, 1f), out _), "Hurdle failed.");

            var humanWalk = new MotorModel
            {
                version = 3,
                task = MotorTask.Walk,
                character = CharacterKind.Human,
                rig = MotorRig.LayoutFor(CharacterKind.Human),
                environment = MotorModel.EnvironmentFor(MotorTask.Walk, CharacterKind.Human),
                completedPairs = 18,
                observations = MotorPolicy.Features,
                actions = MotorPolicy.Outputs,
                weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Human)
            };
            var humanJump = new MotorModel
            {
                version = 3,
                task = MotorTask.Jump,
                character = CharacterKind.Human,
                rig = MotorRig.LayoutFor(CharacterKind.Human),
                environment = MotorModel.EnvironmentFor(MotorTask.Jump, CharacterKind.Human),
                completedPairs = 11,
                observations = MotorPolicy.Features,
                actions = MotorPolicy.Outputs,
                weights = MotorPolicy.CreateRecommendedParameters(MotorTask.Jump, CharacterKind.Human)
            };
            var navOpenMap = RunningCourse.MapWithoutHurdles(customCourse);
            var qNavModel = TrainQuickNavModel(navOpenMap, LearningMethod.QLearning, 120, 777);

            var entry = new LeaderboardEntry
            {
                character = CharacterKind.Human,
                courseName = "사용자 코스 (12×10)",
                timeSeconds = 11.4f,
                distance = 13.5f,
                collisions = 0,
                jumpSummary = "성공",
                walkSource = MotorSource.Learned,
                jumpSource = MotorSource.Learned,
                navMode = CourseNavMode.LearnedAi,
                hasWalkModel = true,
                hasJumpModel = true,
                hasNavModel = true
            };
            var snap = new LeaderboardSnapshot
            {
                hasWalkModel = true,
                walkModel = humanWalk,
                hasJumpModel = true,
                jumpModel = humanJump,
                hasNavModel = true,
                navModel = qNavModel,
                hasCourseMap = true,
                courseMap = MapData.Capture(customCourse),
                courseTimeLimit = 80f
            };
            Assert(ModelLibrary.SaveLeaderboardEntry("Human_Champ", entry, snap, out int rank, out _) && rank == 1,
                "Human_Champ leaderboard save failed.");

            // 1. '따로 저장' 실행 + 동일 이름 재저장 시 자동 중복 정리 확인
            var savedLb = ModelLibrary.ListLeaderboard(CharacterKind.Human)[0];
            Assert(ModelLibrary.ExportLeaderboardEntryToLibrary("PermanentCopy", savedLb, out string exportMsg),
                $"Manual export failed: {exportMsg}");
            Assert(exportMsg.Contains("PermanentCopy") && exportMsg.Contains("걷기 모델") &&
                   exportMsg.Contains("점프 모델") && exportMsg.Contains("길찾기 모델") && exportMsg.Contains("코스 맵"),
                $"Export summary mismatch: {exportMsg}");

            Assert(ModelLibrary.ExportLeaderboardEntryToLibrary("PermanentCopy", savedLb, out _),
                "Second export with same name must succeed via auto-unique naming.");

            // 2. 리더보드 전체 초기화 (스냅샷 파일 삭제)
            Assert(ModelLibrary.ClearLeaderboard(CharacterKind.Human) == 1, "ClearLeaderboard(Human) must remove 1 entry.");
            Assert(ModelLibrary.ListLeaderboard(CharacterKind.Human).Count == 0, "Human leaderboard must be empty.");
            Assert(ModelLibrary.LoadLeaderboardSnapshot(savedLb.id) == null, "Leaderboard snapshot must be deleted.");

            // 3. 디스크에서 새로 조회(앱 재시작 시뮬레이션) 시 독립 복사된 모델·맵 온전히 복원 확인
            var walks = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Walk, CharacterKind.Human);
            var jumps = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Jump, CharacterKind.Human);
            var navs = ModelLibrary.ListUnifiedNavigationEntries(requireTrainedModel: true);
            var maps = ModelLibrary.ListSavedMaps(includeLeaderboard: false);

            var copiedWalk = walks.Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == "PermanentCopy");
            var copiedJump = jumps.Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == "PermanentCopy");
            var copiedNav = navs.Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == "PermanentCopy");
            var copiedMap = maps.Find(m => m.origin == MapOriginKind.Course && m.name == "PermanentCopy");
            var dupMap = maps.Find(m => m.origin == MapOriginKind.Course && m.name != "PermanentCopy" && m.name.StartsWith("PermanentCopy"));

            Assert(copiedWalk != null && ArraysEqual(ModelLibrary.LoadMotorModel(copiedWalk, MotorTask.Walk, CharacterKind.Human).weights, humanWalk.weights),
                "Exported Human Walk model did not survive leaderboard reset.");
            Assert(copiedJump != null && ArraysEqual(ModelLibrary.LoadMotorModel(copiedJump, MotorTask.Jump, CharacterKind.Human).weights, humanJump.weights),
                "Exported Human Jump model did not survive leaderboard reset.");
            Assert(copiedNav != null, "Exported Q-learning Nav model did not survive leaderboard reset.");
            var loadedNav = ModelLibrary.LoadNavigationBundle(copiedNav);
            Assert(loadedNav.TryRestoreSavedMap(out var restoredNavMap) && restoredNavMap.MapKey() == navOpenMap.MapKey(),
                "Exported Nav model must carry restored hurdle-free map.");
            Assert(loadedNav.TryRoute(restoredNavMap, out var route, out string routeErr) && route.Count >= 2,
                $"Exported Q-learning Nav model failed TryRoute after leaderboard reset: {routeErr}");
            Assert(copiedMap != null && ModelLibrary.LoadSavedMap(copiedMap).MapKey() == customCourse.MapKey(),
                "Exported Course map did not survive leaderboard reset.");
            Assert(dupMap != null, "Duplicate export name should auto-generate a unique name.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestPreparedLeaderboardExport()
    {
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_PrepLbExport_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            var course2 = RunningCourse.CreateMap(1);
            foreach (CharacterKind ch in new[] { CharacterKind.Technyong, CharacterKind.Human })
            {
                var walkPrep = MotorModel.CreatePreparedSnapshot(MotorTask.Walk, ch);
                var jumpPrep = MotorModel.CreatePreparedSnapshot(MotorTask.Jump, ch);
                Assert(walkPrep.Compatible(MotorTask.Walk, ch) && walkPrep.HasValidSettings(MotorTask.Walk, ch),
                    $"Prepared Walk snapshot invalid for {ch}.");
                Assert(jumpPrep.Compatible(MotorTask.Jump, ch) && jumpPrep.HasValidSettings(MotorTask.Jump, ch),
                    $"Prepared Jump snapshot invalid for {ch}.");

                var entry = new LeaderboardEntry
                {
                    character = ch,
                    courseName = "추천 코스 2 (다중 허들)",
                    timeSeconds = 19.5f,
                    distance = 22.0f,
                    collisions = 0,
                    jumpSummary = "성공 (2/2)",
                    walkLabel = "기본 추천 버전",
                    jumpLabel = "기본 추천 버전",
                    navLabel = "일반 탐색 (A*)",
                    walkSource = MotorSource.Prepared,
                    jumpSource = MotorSource.Prepared,
                    navMode = CourseNavMode.Classical,
                    hasWalkModel = true,
                    hasJumpModel = true,
                    hasNavModel = false
                };
                var snap = new LeaderboardSnapshot
                {
                    hasWalkModel = true,
                    walkModel = walkPrep,
                    hasWalkSettings = true,
                    walkSettings = walkPrep.savedSettings,
                    walkTarget = walkPrep.savedWalkTarget,
                    hasJumpModel = true,
                    jumpModel = jumpPrep,
                    hasJumpSettings = true,
                    jumpSettings = jumpPrep.savedSettings,
                    hasCourseMap = true,
                    courseMap = MapData.Capture(course2),
                    courseTimeLimit = 65f
                };

                string recName = $"PrepRun_{ch}";
                Assert(ModelLibrary.SaveLeaderboardEntry(recName, entry, snap, out int rank, out _) && rank == 1,
                    $"Prepared leaderboard save failed for {ch}.");
                var lbItem = ModelLibrary.ListLeaderboard(ch)[0];

                string backupName = $"PrepBackup_{ch}";
                Assert(ModelLibrary.ExportLeaderboardEntryToLibrary(backupName, lbItem, out string summary),
                    $"Prepared export failed for {ch}: {summary}");
                Assert(summary.Contains("걷기 모델") && summary.Contains("점프 모델") && summary.Contains("코스 맵"),
                    $"Prepared export summary missing expected items for {ch}: {summary}");

                // 리더보드 초기화 후에도 독립 복사본이 남아 정상 불러오기 및 정책 생성 가능해야 함
                ModelLibrary.ClearLeaderboard(ch);
                Assert(ModelLibrary.ListLeaderboard(ch).Count == 0, $"Leaderboard should be empty for {ch}.");

                var walkEntry = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Walk, ch)
                    .Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == backupName);
                var jumpEntry = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Jump, ch)
                    .Find(e => e.kind == SavedEntryKind.TrainedModel && e.name == backupName);
                var mapEntry = ModelLibrary.ListSavedMaps(includeLeaderboard: false)
                    .Find(m => m.origin == MapOriginKind.Course && m.name == backupName);

                Assert(walkEntry != null, $"Exported Prepared Walk entry missing for {ch}.");
                Assert(jumpEntry != null, $"Exported Prepared Jump entry missing for {ch}.");
                Assert(mapEntry != null, $"Exported Prepared Course map missing for {ch}.");

                var loadedWalk = ModelLibrary.LoadMotorBundle(walkEntry, MotorTask.Walk, ch);
                var loadedJump = ModelLibrary.LoadMotorBundle(jumpEntry, MotorTask.Jump, ch);
                Assert(loadedWalk.Compatible(MotorTask.Walk, ch) && loadedWalk.HasValidSettings(MotorTask.Walk, ch),
                    $"Loaded Prepared Walk bundle invalid for {ch}.");
                Assert(loadedJump.Compatible(MotorTask.Jump, ch) && loadedJump.HasValidSettings(MotorTask.Jump, ch),
                    $"Loaded Prepared Jump bundle invalid for {ch}.");
                Assert(ModelLibrary.LoadSavedMap(mapEntry).MapKey() == course2.MapKey(),
                    $"Loaded Prepared Course map mismatch for {ch}.");

                // 복원된 가중치로 실제 MotorPolicy 인스턴스 생성 가능 여부 검증
                var walkPolicy = new MotorPolicy(MotorTask.Walk, ch, loadedWalk.weights);
                var jumpPolicy = new MotorPolicy(MotorTask.Jump, ch, loadedJump.weights);
                Assert(walkPolicy != null && jumpPolicy != null, "MotorPolicy instantiation failed.");
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestMotorOptimizerOddResumeAndBestCenter()
    {
        var cfg = MotorSettings.Recommended(MotorTask.Walk, CharacterKind.Technyong);
        cfg.rate = 0.25f;
        cfg.initial = MotorPolicy.CreateRecommendedParameters(MotorTask.Walk, CharacterKind.Technyong);
        cfg.manual = true;
        var opt = new MotorOptimizer(cfg);

        // 1. 평가 직전 center(c0)가 TrackBest에 기록되고, Observe로 center가 c1으로 갱신되어도 BestCenter는 c0를 유지해야 함
        float[] c0 = opt.Model(MotorTask.Walk, CharacterKind.Technyong).weights;
        Assert(opt.IsPositiveNext && !opt.HasBestCenter, "Fresh optimizer must start on positive rollout with no tracked best.");

        float[] p1Pos = opt.Candidate();
        opt.Observe(30f);
        Assert(!opt.IsPositiveNext && opt.Pairs == 0, "After 1st rollout, optimizer must await negative rollout.");

        float[] p1Neg = opt.Candidate();
        // +noise / -noise 대칭 검증 (클램프 범위 내)
        for (int i = 0; i < c0.Length; i++)
        {
            if (Mathf.Abs(p1Pos[i]) < 9.9f && Mathf.Abs(p1Neg[i]) < 9.9f)
                Assert(Mathf.Abs(0.5f * (p1Pos[i] + p1Neg[i]) - c0[i]) < 1e-4f,
                    $"Pair 1 candidates must be symmetric around c0 at index {i}.");
        }

        // 수정된 호출 순서: Observe 전에 평가된 center(c0)를 TrackBest로 기록한 뒤 Observe로 c1 갱신
        opt.TrackBest(20f, pairSucceededWithoutFall: true);
        opt.Observe(10f);
        Assert(opt.Pairs == 1 && opt.IsPositiveNext && opt.HasBestCenter, "Pair 1 completion state mismatch.");

        float[] c1 = opt.Model(MotorTask.Walk, CharacterKind.Technyong).weights;
        Assert(!ArraysEqual(c0, c1, 1e-6f), "Pair 1 Observe must update center from c0 to c1.");
        Assert(ArraysEqual(opt.BestCenter, c0, 1e-6f),
            "BestCenter must store pre-update evaluated center c0, not unevaluated c1.");

        // 2. 홀수(3번째) 에피소드 실행 후 중지 -> ResetPendingPair() 호출 시 다음 쌍의 (+noise/-noise) 짝이 정확히 맞아야 함
        opt.Candidate();
        opt.Observe(5f);
        Assert(!opt.IsPositiveNext && opt.Pairs == 1, "Odd episode must leave optimizer waiting for negative rollout.");

        opt.ResetPendingPair();
        Assert(opt.IsPositiveNext && opt.Pairs == 1, "ResetPendingPair must restore IsPositiveNext=true without altering Pairs.");

        float[] centerBeforePair2 = opt.Model(MotorTask.Walk, CharacterKind.Technyong).weights;
        float[] p2Pos = opt.Candidate();
        opt.Observe(-5f);
        float[] p2Neg = opt.Candidate();
        for (int i = 0; i < centerBeforePair2.Length; i++)
        {
            if (Mathf.Abs(p2Pos[i]) < 9.9f && Mathf.Abs(p2Neg[i]) < 9.9f)
                Assert(Mathf.Abs(0.5f * (p2Pos[i] + p2Neg[i]) - centerBeforePair2[i]) < 1e-4f,
                    $"Post-resume pair candidates must be symmetric around current center at index {i}.");
        }

        // 나쁜 보상으로 Pair 2 완료 -> center는 더 나쁜 c2로 이동하지만 BestCenter는 여전히 c0 유지
        opt.TrackBest(-15f, pairSucceededWithoutFall: false);
        opt.Observe(-25f);
        Assert(opt.Pairs == 2 && opt.IsPositiveNext, "Pair 2 must complete cleanly after odd-episode resume.");
        float[] c2 = opt.Model(MotorTask.Walk, CharacterKind.Technyong).weights;
        Assert(!ArraysEqual(c2, c0, 1e-6f), "Pair 2 should move center away from c0.");

        // 3. 정상 종료 시 RestoreBestCenter() 호출하면 최고 평가 가중치(c0)가 정확히 복원되어야 함
        opt.RestoreBestCenter();
        float[] restored = opt.Model(MotorTask.Walk, CharacterKind.Technyong).weights;
        Assert(ArraysEqual(restored, c0, 1e-6f), "RestoreBestCenter must restore evaluated best center c0.");
    }

    static void TestNavigationPolicyMethodPreserved()
    {
        var map = ContinuousMap.ExampleMaze();
        var qPol = LearningPolicy.Create(LearningMethod.QLearning, LearningSettings.Recommended(LearningMethod.QLearning), map, new System.Random(11));
        var dqnPol = LearningPolicy.Create(LearningMethod.Dqn, LearningSettings.Recommended(LearningMethod.Dqn), map, new System.Random(22));
        var rePol = LearningPolicy.Create(LearningMethod.Reinforce, LearningSettings.Recommended(LearningMethod.Reinforce), map, new System.Random(33));

        Assert(qPol.Method == LearningMethod.QLearning, "TabularPolicy.Method must be QLearning.");
        Assert(dqnPol.Method == LearningMethod.Dqn, "DqnTrainer.Method must be Dqn.");
        Assert(rePol.Method == LearningMethod.Reinforce, "ReinforcePolicy.Method must be Reinforce.");

        // 잘못된 UI 알고리즘을 넘겨도 NavigationModel.Capture가 실제 policy.Method를 보존하고 Validate 통과해야 함
        var capDqn = NavigationModel.Capture(dqnPol, LearningMethod.QLearning, map, 240);
        capDqn.Validate();
        Assert(capDqn.method == LearningMethod.Dqn, $"DQN capture must preserve Dqn method, got {capDqn.method}.");

        var capRe = NavigationModel.Capture(rePol, LearningMethod.Dqn, map, 240);
        capRe.Validate();
        Assert(capRe.method == LearningMethod.Reinforce, $"REINFORCE capture must preserve Reinforce method, got {capRe.method}.");

        var capQ = NavigationModel.Capture(qPol, LearningMethod.Reinforce, map, 220);
        capQ.Validate();
        Assert(capQ.method == LearningMethod.QLearning, $"Q-learning capture must preserve QLearning method, got {capQ.method}.");

        // SimulationApp UI 탭 전환 시뮬레이션: DQN 학습 완료 후 UI만 Q-learning으로 바꿔도 모델 저장은 DQN, 설정 저장은 Q-learning 설정 전용으로 분리
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_NavMethodTest_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        GameObject host = null;
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            host = new GameObject("NavMethodTestHost");
            var app = host.AddComponent<SimulationApp>();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            typeof(SimulationApp).GetMethod("Start", flags).Invoke(app, null);
            var view = (SimulationView)typeof(SimulationApp).GetField("view", flags).GetValue(app);

            app.OpenNavigation();
            var navMap = app.CurrentNavigationMap;
            var dqnCfg = LearningSettings.Recommended(LearningMethod.Dqn);
            var trainedDqn = LearningPolicy.Create(LearningMethod.Dqn, dqnCfg, navMap, new System.Random(55));
            typeof(SimulationApp).GetField("policy", flags).SetValue(app, trainedDqn);
            typeof(SimulationApp).GetField("policyMethod", flags).SetValue(app, trainedDqn.Method);
            typeof(SimulationApp).GetField("learningSettings", flags).SetValue(app, dqnCfg);
            typeof(SimulationApp).GetField("ready", flags).SetValue(app, true);

            // UI 탭만 Q-learning으로 전환
            view.UseLearningMethod(LearningMethod.QLearning);
            Assert(view.Learning == LearningMethod.QLearning, "UI should now show QLearning.");
            Assert(app.SuggestNavigationModelName().Contains("DQN"),
                $"SuggestNavigationModelName must reflect actual DQN policy, got {app.SuggestNavigationModelName()}.");

            // 1) 모델 저장(SaveNavigationNamed) -> 실제 DQN으로 저장되고 Validate 통과
            Assert(app.SaveNavigationNamed("UiSwitched_DqnModel", overwrite: true, out string saveMsg),
                $"SaveNavigationNamed failed after UI switch: {saveMsg}");
            var savedModelEntry = ModelLibrary.ListUnifiedNavigationEntries(requireTrainedModel: true)
                .Find(e => e.name == "UiSwitched_DqnModel");
            Assert(savedModelEntry != null && savedModelEntry.navMethod == LearningMethod.Dqn,
                "Saved model entry must record actual Dqn method.");
            var loadedModel = ModelLibrary.LoadNavigationModel(savedModelEntry);
            loadedModel.Validate();
            Assert(loadedModel.method == LearningMethod.Dqn && loadedModel.savedSettings.learning == LearningMethod.Dqn,
                "Loaded model and bundled settings must preserve actual Dqn method.");

            // 2) 불일치 상태(UI=QLearning, policy=DQN)에서 설정 저장(SaveNavigationSettingsNamed) -> DQN 가중치를 오첨부하지 않고 QLearning 설정만 저장
            Assert(app.SaveNavigationSettingsNamed("UiSwitched_QSettingsOnly", overwrite: true, out string setMsg),
                $"SaveNavigationSettingsNamed failed: {setMsg}");
            var savedSetEntry = ModelLibrary.ListUnifiedNavigationEntries(requireTrainedModel: false)
                .Find(e => e.name == "UiSwitched_QSettingsOnly");
            Assert(savedSetEntry != null && !savedSetEntry.hasModel && savedSetEntry.navMethod == LearningMethod.QLearning,
                "Settings saved while UI mismatches policy must not attach mismatched DQN weights.");

            // 3) UI를 다시 DQN으로 맞춘 뒤 설정 저장 -> 일치하므로 DQN 모델 첨부됨
            view.UseLearningMethod(LearningMethod.Dqn);
            Assert(app.SaveNavigationSettingsNamed("UiMatched_DqnSettings", overwrite: true, out _),
                "SaveNavigationSettingsNamed failed when UI matches policy.");
            var matchedEntry = ModelLibrary.ListUnifiedNavigationEntries(requireTrainedModel: false)
                .Find(e => e.name == "UiMatched_DqnSettings");
            Assert(matchedEntry != null && matchedEntry.hasModel && matchedEntry.navMethod == LearningMethod.Dqn,
                "Settings saved when UI matches policy must attach the trained DQN model.");
        }
        finally
        {
            if (host != null) UnityEngine.Object.DestroyImmediate(host);
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestMultiHurdleChainFallbackToApproach()
    {
        // 양쪽 벽으로 막혀 2개의 허들을 반드시 연속 통과(TryChainHurdles)해야 하는 10x16 코스 구성
        var map = new ContinuousMap(10, 16);
        Assert(map.TryEndpoint(new Vector2(3.9f, 5.45f), true, out _), "Start endpoint failed.");
        Assert(map.TryEndpoint(new Vector2(5f, 14.5f), false, out _), "Goal endpoint failed.");

        // 1번 허들(y=6.0) 양옆을 벽으로 막음
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(1.74f, 6.0f), 0f, 1.08f), out _), "H1 left wall failed.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(8.26f, 6.0f), 0f, 1.08f), out _), "H1 right wall failed.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Hurdle, new Vector2(5f, 6.0f), 0f, 1f), out _), "H1 hurdle failed.");

        // 2번 허들(y=11.0) 양옆도 벽으로 막음 -> 단일 허들 경로 불가능, 반드시 TryChainHurdles 실행
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(1.74f, 11.0f), 0f, 1.08f), out _), "H2 left wall failed.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(8.26f, 11.0f), 0f, 1.08f), out _), "H2 right wall failed.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Hurdle, new Vector2(5f, 11.0f), 0f, 1f), out _), "H2 hurdle failed.");

        // 1번 허들의 align과 preLaunch를 모두 막되 approach만 열어 두는 장애물 배치
        var h1 = map.Obstacles[2];
        float halfD = h1.HalfSize.y;
        Vector2 approach = h1.ToWorld(new Vector2(0f, -(halfD + .155f)));
        Vector2 align = h1.ToWorld(new Vector2(0f, -(halfD + .155f + 1.35f)));
        Vector2 preLaunch = h1.ToWorld(new Vector2(0f, -(halfD + ContinuousMap.Radius + .06f)));

        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Crate, align, 0f, 0.7f), out _), "Align blocker failed.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Column, preLaunch + new Vector2(0.30f, -0.42f), 0f, 0.55f), out _), "PreLaunch blocker failed.");

        // 실제로 align과 preLaunch가 막히고 approach가 열렸는지 사전 검증
        Assert(!map.PointClear(align), "Test setup expected align to be blocked.");
        Assert(!map.PointClear(preLaunch), "Test setup expected preLaunch to be blocked.");
        Assert(map.PointClearIgnoring(approach, 2), "Test setup expected approach to remain clear.");

        bool ok = RunningCourse.PreparedRoute(map, SearchMethod.AStar, out var route, out var crossings, CharacterKind.Technyong);
        Assert(ok && crossings.Count == 2, $"TryChainHurdles must succeed via approach fallback, ok={ok}, crossings={crossings.Count}.");
        Assert(Vector2.Distance(route[crossings[0].LaunchWaypointIndex], crossings[0].Approach) < 1e-4f,
            "LaunchWaypointIndex must point to exact approach waypoint.");
        // approach 중복 추가 없음 확인
        for (int i = 1; i < route.Count; i++)
            Assert(Vector2.Distance(route[i - 1], route[i]) > 1e-4f, $"Duplicate consecutive waypoint found at index {i}.");
    }

    static void TestLowGoalRewardReachedFlag()
    {
        var map = new ContinuousMap(8, 8);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

        // 1) GoalReward = 5f (<= 10f) 환경에서 DQN / REINFORCE가 reached=true로 goalReplay에 성공 궤적을 저장해야 함
        foreach (var method in new[] { LearningMethod.Dqn, LearningMethod.Reinforce })
        {
            var cfg = LearningSettings.Recommended(method);
            cfg.GoalReward = 5f;
            var polReached = LearningPolicy.Create(method, cfg, map, new System.Random(101));
            var polNotReached = LearningPolicy.Create(method, cfg, map, new System.Random(101));

            var s0 = map.Observe(map.Start, false, true);
            var s1 = map.Observe(map.Goal, false, true);
            var act = new Steering(0, 0f);

            polReached.Observe(s0, act, 5f, s1, terminal: true, reached: true);
            polNotReached.Observe(s0, act, 5f, s1, terminal: true, reached: false);

            int gcReached = (int)polReached.GetType().GetField("goalCount", flags).GetValue(polReached);
            int gcNotReached = (int)polNotReached.GetType().GetField("goalCount", flags).GetValue(polNotReached);
            Assert(gcReached > 0, $"{method} must populate goalReplay when reached=true even with GoalReward=5.");
            Assert(gcNotReached == 0, $"{method} must NOT populate goalReplay when reached=false.");
        }

        // 2) Q-learning(TabularPolicy)도 GoalReward=5f, reached=true일 때 epReached=true 및 풀스케일 역방향 백업이 동작해야 함
        var qCfg = LearningSettings.Recommended(LearningMethod.QLearning);
        qCfg.GoalReward = 5f;
        var qReached = LearningPolicy.Create(LearningMethod.QLearning, qCfg, map, new System.Random(202));
        var qNotReached = LearningPolicy.Create(LearningMethod.QLearning, qCfg, map, new System.Random(202));

        var qs0 = map.Observe(new Vector2(2f, 2f), false, false);
        var qs1 = map.Observe(new Vector2(2.5f, 2f), false, false);
        var qs2 = map.Observe(map.Goal, false, false);
        var qAct = new Steering(0, 0f);

        qReached.Observe(qs0, qAct, -0.04f, qs1, terminal: false, reached: false);
        qReached.Observe(qs1, qAct, 5f, qs2, terminal: true, reached: true);
        Assert((bool)qReached.GetType().GetField("epReached", flags).GetValue(qReached),
            "TabularPolicy must set epReached=true when reached=true even with GoalReward=5.");
        qReached.EndEpisode();

        qNotReached.Observe(qs0, qAct, -0.04f, qs1, terminal: false, reached: false);
        qNotReached.Observe(qs1, qAct, 5f, qs2, terminal: true, reached: false);
        Assert(!(bool)qNotReached.GetType().GetField("epReached", flags).GetValue(qNotReached),
            "TabularPolicy must keep epReached=false when reached=false.");
        qNotReached.EndEpisode();

        float[][] valsR = (float[][])qReached.GetType().GetField("values", flags).GetValue(qReached);
        float[][] valsN = (float[][])qNotReached.GetType().GetField("values", flags).GetValue(qNotReached);
        Assert(valsR[qs0.FineBin][0] > valsN[qs0.FineBin][0] + 0.5f,
            $"TabularPolicy full-scale backup should propagate stronger Q-value (reached={valsR[qs0.FineBin][0]:F3}, notReached={valsN[qs0.FineBin][0]:F3}).");
    }

    static void TestBoundaryAdjacentGoalPotentialAndObserve()
    {
        // 목표점을 코너 경계 근처 (0.35, 0.35)에 배치 -> goalBin=(0,0)의 셀 중심 (0.25, 0.25)은 Radius=0.32 미만이라 막힘
        var map = new ContinuousMap(10, 10);
        Assert(map.TryEndpoint(new Vector2(5f, 5f), true, out _), "Start failed.");
        Assert(map.TryEndpoint(new Vector2(0.35f, 0.35f), false, out _), "Boundary-adjacent goal failed.");
        Assert(!map.PointClear(new Vector2(0.25f, 0.25f)), "Expected goalBin cell center (0.25,0.25) to be blocked by boundary.");

        // 1) GeodesicPotential()이 goalBin 중심이 막혀도 끊기지 않고 전체 도달 가능 영역에 유한 거리를 채워야 함
        float[] geo = map.GeodesicPotential();
        var startObs = map.Observe(map.Start, false, false);
        Assert(DataFiles.Finite(geo[startObs.Bin]) && geo[startObs.Bin] > 3f && geo[startObs.Bin] < 12f,
            $"GeodesicPotential must stay finite for boundary-adjacent goal, got {geo[startObs.Bin]}.");

        // 2) 목표 반경(0.36) 도달로 Step()은 성공하지만 풀 StepLength(0.9)는 경계 밖으로 나가는 위치에서
        //    Observe()의 행동 막힘 판정(values[4 + 0])이 0f(이동 가능)로 Step()과 일치해야 함
        Vector2 nearPos = new Vector2(0.95f, 0.35f);
        float angleToGoal = map.GoalAngle(nearPos);
        Assert(map.Step(nearPos, angleToGoal, out _, out bool reached) && reached,
            "Step toward boundary-adjacent goal should succeed and reach goal.");
        Assert(!map.SegmentClear(nearPos, nearPos + new Vector2(Mathf.Cos(angleToGoal), Mathf.Sin(angleToGoal)) * ContinuousMap.StepLength),
            "Full StepLength segment should overshoot boundary.");
        var obs = map.Observe(nearPos, legacy: false, withFeatures: true);
        Assert(Mathf.Abs(obs.Features[4]) < 1e-6f,
            $"Observe action 0 must report clear (0f) matching Step(), got {obs.Features[4]}.");
    }

    static void TestCharacterScopedMotorReset()
    {
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_CharResetTest_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            var techWalk = MotorModel.CreatePreparedSnapshot(MotorTask.Walk, CharacterKind.Technyong);
            var humanWalk = MotorModel.CreatePreparedSnapshot(MotorTask.Walk, CharacterKind.Human);
            ModelLibrary.SaveMotorModel("TechWalkOnly", MotorTask.Walk, CharacterKind.Technyong, techWalk, true, out _);
            ModelLibrary.SaveMotorModel("HumanWalkKeep", MotorTask.Walk, CharacterKind.Human, humanWalk, true, out _);

            Assert(ModelLibrary.CountSavedMotorData(MotorTask.Walk, CharacterKind.Technyong) == 1, "Technyong walk count must be 1.");
            Assert(ModelLibrary.CountSavedMotorData(MotorTask.Walk, CharacterKind.Human) == 1, "Human walk count must be 1.");

            int removed = ModelLibrary.ClearMotorCategory(MotorTask.Walk, CharacterKind.Technyong);
            Assert(removed == 1, $"Clearing Technyong walk should remove 1 item, got {removed}.");
            Assert(ModelLibrary.CountSavedMotorData(MotorTask.Walk, CharacterKind.Technyong) == 0, "Technyong walk count must drop to 0.");
            Assert(ModelLibrary.CountSavedMotorData(MotorTask.Walk, CharacterKind.Human) == 1, "Human walk count must remain 1.");

            var humanList = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Walk, CharacterKind.Human);
            Assert(humanList.Count == 1 && humanList[0].name == "HumanWalkKeep",
                "Human walk entry must remain intact after clearing Technyong walk.");
            Assert(ModelLibrary.LoadMotorModel(humanList[0], MotorTask.Walk, CharacterKind.Human).Compatible(MotorTask.Walk, CharacterKind.Human),
                "Remaining Human walk model must load cleanly.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestWeightsAutoCloseNoNre()
    {
        GameObject host = null;
        try
        {
            host = new GameObject("WeightsCloseTestHost");
            var app = host.AddComponent<SimulationApp>();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            typeof(SimulationApp).GetMethod("Start", flags).Invoke(app, null);
            var view = (SimulationView)typeof(SimulationApp).GetField("view", flags).GetValue(app);

            view.UseLearningMethod(LearningMethod.Dqn);
            view.ShowRun(3f);
            view.TrainedValues("weights", new float[QNetwork.ParameterCount]);
            var weightsRect = (RectTransform)typeof(SimulationView).GetField("weights", flags).GetValue(view);
            var showWeightsBtn = (UnityEngine.UI.Button)typeof(SimulationView).GetField("showWeights", flags).GetValue(view);
            var stopBtn = (UnityEngine.UI.Button)typeof(SimulationView).GetField("stop", flags).GetValue(view);
            var demoBtn = (UnityEngine.UI.Button)typeof(SimulationView).GetField("demo", flags).GetValue(view);
            var saveNavBtn = (UnityEngine.UI.Button)typeof(SimulationView).GetField("saveNavigation", flags).GetValue(view);
            var toggleMethod = typeof(SimulationView).GetMethod("ToggleWeights", flags);

            // 1) 가중치 창 펼친 상태에서 일반 탐색(aiMode:false)으로 전환 -> showWeights 비활성 후에도 NRE 없이 닫히고 버튼 상태 정상 갱신
            toggleMethod.Invoke(view, null);
            Assert(weightsRect.gameObject.activeSelf, "Weights panel must be active after ToggleWeights.");
            view.Controls(aiMode: false, busy: false, ready: true);
            Assert(!weightsRect.gameObject.activeSelf, "Weights panel must close when aiMode is false.");
            Assert(showWeightsBtn.GetComponentInChildren<UnityEngine.UI.Text>(true).text == "초기·최종 가중치와 편향 보기",
                "showWeights caption must reset when auto-closed.");
            Assert(!stopBtn.interactable && demoBtn.interactable && saveNavBtn.interactable,
                "stop/demo/saveNavigation interactable states must update cleanly after auto-closing weights.");

            // 2) 다시 펼친 상태에서 Q-learning으로 전환 -> showWeights 비활성 후에도 NRE 없이 닫히고 버튼 상태 정상 갱신
            view.UseLearningMethod(LearningMethod.Dqn);
            view.Controls(aiMode: true, busy: false, ready: true);
            toggleMethod.Invoke(view, null);
            Assert(weightsRect.gameObject.activeSelf, "Weights panel must reopen on DQN.");
            view.UseLearningMethod(LearningMethod.QLearning);
            view.Controls(aiMode: true, busy: true, ready: false);
            Assert(!weightsRect.gameObject.activeSelf, "Weights panel must close when switching to QLearning.");
            Assert(showWeightsBtn.GetComponentInChildren<UnityEngine.UI.Text>(true).text == "초기·최종 가중치와 편향 보기",
                "showWeights caption must reset on QLearning auto-close.");
            Assert(stopBtn.interactable && !demoBtn.interactable && !saveNavBtn.interactable,
                "stop/demo/saveNavigation states must reflect busy=true, ready=false cleanly.");
        }
        finally
        {
            if (host != null) UnityEngine.Object.DestroyImmediate(host);
        }
    }

    static void TestRlTruncationBootstrapAndCheckpointSync()
    {
        var map = new ContinuousMap(8, 8);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

        // 1) Q-learning: 학습률 0.01f가 0.06f로 강제 상향되지 않아야 하며, 시간초과(terminal=true, reached=false)에서도 부트스트랩해야 함
        var qCfg = LearningSettings.Recommended(LearningMethod.QLearning);
        qCfg.LearningRate = 0.01f;
        var qPol = LearningPolicy.Create(LearningMethod.QLearning, qCfg, map, new System.Random(1));
        var s0 = map.Observe(new Vector2(2f, 2f), false, false);
        var s1 = map.Observe(new Vector2(3f, 2f), false, false);
        var s2 = map.Observe(map.Goal, false, false);
        var act = new Steering(0, 0f);
        qPol.Observe(s1, act, 10f, s2, terminal: true, reached: true);
        float[][] qVals = (float[][])qPol.GetType().GetField("values", flags).GetValue(qPol);
        Assert(qVals[s1.FineBin][0] < 0.2f, $"Q-learning lr=0.01 must not be forced up to 0.06, got Q={qVals[s1.FineBin][0]:F4}.");

        float beforeTrunc = qVals[s0.FineBin][0];
        qPol.Observe(s0, act, 0f, s1, terminal: true, reached: false);
        Assert(qVals[s0.FineBin][0] > beforeTrunc, "Time-limit truncation (terminal=true, reached=false) must bootstrap from next state.");

        // 2) REINFORCE / DQN 체크포인트 캡처·복원이 target / critic / targetCritic까지 함께 복원해야 함
        foreach (var method in new[] { LearningMethod.Dqn, LearningMethod.Reinforce })
        {
            var cfg = LearningSettings.Recommended(method);
            var pol = LearningPolicy.Create(method, cfg, map, new System.Random(7));
            object cp = pol.CaptureCheckpoint();
            var ns0 = map.Observe(map.Start, false, true);
            var ns1 = map.Observe(new Vector2(3f, 3f), false, true);
            for (int i = 0; i < 40; i++)
                pol.Observe(ns0, act, 1f, ns1, terminal: i == 39, reached: false);

            var auxField = method == LearningMethod.Dqn ? "target" : "targetCritic";
            var auxNet = (QNetwork)pol.GetType().GetField(auxField, flags).GetValue(pol);
            float[] beforeRestore = (float[])auxNet.Parameters.Clone();

            pol.RestoreCheckpoint(cp);
            float[] afterRestore = (float[])auxNet.Parameters.Clone();
            Assert(!ArraysEqual(beforeRestore, afterRestore, 1e-7f), $"{method} RestoreCheckpoint must also restore {auxField}.");
        }
    }

    static void TestContinuousMapStepInsideGoalAndScaleGuard()
    {
        var map = new ContinuousMap(10, 10);
        // Scale <= 0 장애물은 거부되어야 함
        Assert(!map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(5f, 5f), 0f, 0f), out _),
            "TryObstacle must reject zero scale.");
        Assert(!map.TryObstacle(-1, new MapObstacle(ObstacleKind.Crate, new Vector2(5f, 5f), 0f, -1f), out _),
            "TryObstacle must reject negative scale.");

        // GoalRadius 내부 시작점에서도 Step이 목표를 지나치지 않고 reached=true를 반환해야 함
        Vector2 insideGoal = map.Goal + new Vector2(0.12f, 0f);
        Assert(map.Step(insideGoal, 0f, out var nextPos, out bool reached) && reached,
            "Step starting inside GoalRadius must report reached=true.");
        Assert(Vector2.Distance(nextPos, map.Goal) <= ContinuousMap.GoalRadius + 0.01f,
            "Step starting inside GoalRadius must not overshoot outside goal.");
    }

    static void TestRunningCourseSequentialHurdlesWithHurdle()
    {
        // 복도형 2연속 허들 코스에서 WithHurdle(AI 경로)이 이전 허들의 LaunchWaypointIndex를 훼손하지 않고 2개 모두 삽입해야 함
        var map = new ContinuousMap(10, 16);
        Assert(map.TryEndpoint(new Vector2(5f, 2.0f), true, out _), "Start failed.");
        Assert(map.TryEndpoint(new Vector2(5f, 14.0f), false, out _), "Goal failed.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(1.74f, 6.0f), 0f, 1.08f), out _), "H1 left wall.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(8.26f, 6.0f), 0f, 1.08f), out _), "H1 right wall.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Hurdle, new Vector2(5f, 6.0f), 0f, 1f), out _), "H1.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(1.74f, 9.2f), 0f, 1.08f), out _), "H2 left wall.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Wall, new Vector2(8.26f, 9.2f), 0f, 1.08f), out _), "H2 right wall.");
        Assert(map.TryObstacle(-1, new MapObstacle(ObstacleKind.Hurdle, new Vector2(5f, 9.2f), 0f, 1f), out _), "H2.");

        var straightOpenPath = new List<Vector2> { map.Start, map.Goal };
        bool ok = RunningCourse.WithHurdle(map, straightOpenPath, out var route, out var crossings, CharacterKind.Technyong);
        Assert(ok && crossings.Count == 2, $"WithHurdle must connect 2 sequential hurdles, ok={ok}, crossings={crossings.Count}.");
        for (int i = 0; i < crossings.Count; i++)
        {
            int li = crossings[i].LaunchWaypointIndex;
            Assert(li >= 0 && li + 1 < route.Count, $"Crossing {i} LaunchWaypointIndex out of bounds: {li}.");
            Assert(Vector2.Distance(route[li], crossings[i].Approach) < 1e-4f, $"Crossing {i} approach mismatch.");
            Assert(Vector2.Distance(route[li + 1], crossings[i].Exit) < 1e-4f, $"Crossing {i} exit mismatch.");
        }
    }

    static void TestModelLibraryLegacySyncAndPathSafety()
    {
        string root = Path.Combine(Application.persistentDataPath, "Technyong");
        string backupDir = Path.Combine(Path.GetTempPath(), "Technyong_LegacySyncTest_" + Guid.NewGuid().ToString("N"));
        bool hadRoot = Directory.Exists(root);
        if (hadRoot) CopyDirectoryRecursive(root, backupDir);

        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            // 1) 경로 탈출 차단
            bool blockedTraversal = false;
            try { DataFiles.SafePathUnderRoot("../escape"); }
            catch (InvalidDataException) { blockedTraversal = true; }
            Assert(blockedTraversal, "SafePathUnderRoot must reject path traversal.");

            // 2) 레거시 학습 모델이 있는 상태에서 설정 전용 프리셋 생성·삭제 시 레거시 학습 모델이 보존되어야 함
            var legacyModel = MotorModel.CreatePreparedSnapshot(MotorTask.Walk, CharacterKind.Technyong);
            DataFiles.Save(ModelLibrary.LegacyMotorFileName(MotorTask.Walk, CharacterKind.Technyong), legacyModel);
            var setEntry = ModelLibrary.SaveMotorSettingsEntry("SetOnly", MotorTask.Walk, CharacterKind.Technyong,
                MotorSettings.Recommended(MotorTask.Walk, CharacterKind.Technyong), new Vector2(5f, 8f), false, null, true, out _);
            ModelLibrary.DeleteModelEntry(setEntry);
            Assert(DataFiles.Exists(ModelLibrary.LegacyMotorFileName(MotorTask.Walk, CharacterKind.Technyong)),
                "Deleting settings-only preset must not delete an unrelated legacy trained model.");

            // 3) 학습 모델을 같은 이름의 설정 전용 프리셋으로 덮어쓰면 유령 레거시 항목이 부활하지 않아야 함
            ModelLibrary.SaveMotorModel("SameName", MotorTask.Walk, CharacterKind.Technyong, legacyModel, true, out _);
            ModelLibrary.SaveMotorSettingsEntry("SameName", MotorTask.Walk, CharacterKind.Technyong,
                MotorSettings.Recommended(MotorTask.Walk, CharacterKind.Technyong), new Vector2(5f, 8f), false, null, true, out _);
            var unified = ModelLibrary.ListUnifiedMotorEntries(MotorTask.Walk, CharacterKind.Technyong);
            Assert(unified.Count == 1 && !unified[0].hasModel && !unified[0].isLegacy,
                $"Overwriting model with settings must not resurrect a ghost legacy model (count={unified.Count}).");

            // 4) 맵 출처(Navigation -> Course) 덮어쓰기 시 이전 출처 레거시 파일이 정리되어 유령 맵이 남지 않아야 함
            var m1 = new ContinuousMap(10, 10);
            var m2 = RunningCourse.CreateMap(0);
            ModelLibrary.SaveMapEntry("SharedMap", MapOriginKind.Navigation, m1, true, out _);
            ModelLibrary.SaveMapEntry("SharedMap", MapOriginKind.Course, m2, true, out _);
            var maps = ModelLibrary.ListSavedMaps(includeLeaderboard: false);
            Assert(maps.Count == 1 && maps[0].origin == MapOriginKind.Course,
                $"Overwriting map across origins must not resurrect old origin legacy map (count={maps.Count}).");

            // 5) NaN 완주 시간 리더보드 저장 거부
            var badEntry = new LeaderboardEntry
            {
                character = CharacterKind.Technyong,
                courseName = "Bad",
                timeSeconds = float.NaN,
                distance = 10f
            };
            Assert(!ModelLibrary.SaveLeaderboardEntry("NaNRun", badEntry, null, out _, out _),
                "SaveLeaderboardEntry must reject NaN timeSeconds.");

            // 6) 허들 포함 맵으로 캡처한 Q-learning 모델의 TryRoute가 InvalidDataException을 던지지 않아야 함
            var hurdleMap = RunningCourse.CreateMap(0);
            var qPol = LearningPolicy.Create(LearningMethod.QLearning, LearningSettings.Recommended(LearningMethod.QLearning),
                RunningCourse.MapWithoutHurdles(hurdleMap), new System.Random(3));
            var navModel = NavigationModel.Capture(qPol, LearningMethod.QLearning, hurdleMap, 120);
            navModel.TryRoute(hurdleMap, out _, out _);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (hadRoot && Directory.Exists(backupDir))
            {
                CopyDirectoryRecursive(backupDir, root);
                Directory.Delete(backupDir, true);
            }
        }
    }

    static void TestViewNanGuardAndHeadlessStage()
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

        // 1) Headless MotorStage의 Mark/Highlight/DrawRoute/Paint가 셰이더·라인렌더러 없이도 예외를 던지지 않아야 함
        var course = RunningCourse.CreateMap(0);
        var headlessStage = (MotorStage)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(MotorStage));
        typeof(MotorStage).GetField("headless", flags).SetValue(headlessStage, true);
        var paintMethod = typeof(MotorStage).GetMethod("Paint", flags);
        Assert(paintMethod.Invoke(headlessStage, new object[] { Color.white, true }) == null,
            "Headless MotorStage.Paint must return null without throwing.");
        headlessStage.Mark(course.Start, false);
        headlessStage.Highlight(course, 0);
        headlessStage.DrawRoute(new List<Vector2> { course.Start, course.Goal });
        headlessStage.Dispose();
        headlessStage.Dispose(); // 멱등성 확인

        // 2) NaN 속도 입력이 슬라이더를 오염시키지 않아야 함
        GameObject host = null;
        try
        {
            host = new GameObject("NanGuardTestHost");
            var app = host.AddComponent<SimulationApp>();
            typeof(SimulationApp).GetMethod("Start", flags).Invoke(app, null);
            var view = (SimulationView)typeof(SimulationApp).GetField("view", flags).GetValue(app);

            view.SetMotorSpeed(2f, syncInput: true);
            view.SetMotorSpeed(float.NaN, syncInput: true);
            Assert(DataFiles.Finite(view.MotorSpeed) && Mathf.Abs(view.MotorSpeed - 2f) < 1e-4f,
                $"SetMotorSpeed(NaN) must be ignored, got {view.MotorSpeed}.");

            view.SetSpeedInput(4f);
            view.SetSpeedInput(float.NaN);
            Assert(DataFiles.Finite(view.NavigationPreviewSpeed) && Mathf.Abs(view.NavigationPreviewSpeed - 4f) < 1e-4f,
                $"SetSpeedInput(NaN) must be ignored, got {view.NavigationPreviewSpeed}.");
        }
        finally
        {
            if (host != null) UnityEngine.Object.DestroyImmediate(host);
        }
    }

    static void TestDefensiveGuardsLowFixes()
    {
        // 1) QNetwork: batchSize <= 0 / NaN ArgMax / FormatSection 경계 방어
        var net = new QNetwork(new System.Random(5));
        float[] snap = (float[])net.Parameters.Clone();
        var grad = new float[QNetwork.ParameterCount];
        grad[0] = 1f;
        net.ApplyGradient(grad, 0.01f, 0);
        net.ApplyGradient(grad, 0.01f, -4);
        Assert(ArraysEqual(net.Parameters, snap), "QNetwork.ApplyGradient must ignore batchSize <= 0.");

        Assert(QNetwork.ArgMax(new[] { float.NaN, -1f, 0.5f }, 3) == 2,
            "QNetwork.ArgMax must ignore NaN candidates.");
        Assert(QNetwork.FormatSection(snap, snap.Length + 5, 10) == "",
            "QNetwork.FormatSection must return empty string for out-of-range start.");

        // 2) MotorRig.Facing: 영벡터/NaN 입력에도 예외·NaN 없이 회전 반환
        var fZero = MotorRig.Facing(Vector2.zero);
        var fNan = MotorRig.Facing(new Vector2(float.NaN, 1f));
        Assert(DataFiles.Finite(fZero.w) && DataFiles.Finite(fNan.w), "MotorRig.Facing must handle zero/NaN safely.");

        // 3) ContinuousMap 생성자 크기 범위 클램프
        var clamped = new ContinuousMap(0, 99);
        Assert(clamped.Width == ContinuousMap.MinSize && clamped.Depth == ContinuousMap.MaxSize,
            $"ContinuousMap constructor must clamp size to [{ContinuousMap.MinSize},{ContinuousMap.MaxSize}].");

        // 4) NavigationModel.Capture(null, ...) 명시적 ArgumentNullException
        bool threw = false;
        try { NavigationModel.Capture(null, LearningMethod.Dqn, clamped, 100); }
        catch (ArgumentNullException) { threw = true; }
        Assert(threw, "NavigationModel.Capture(null, ...) must throw ArgumentNullException.");

        // 5) MotorOptimizer 빈/비정상 initial 배열 방어 및 MotorPolicy.FormatSection 경계 방어
        var badSettings = MotorSettings.Recommended(MotorTask.Walk, CharacterKind.Technyong);
        badSettings.initial = new float[0];
        var opt = new MotorOptimizer(badSettings);
        Assert(opt.Candidate().Length == MotorPolicy.Parameters,
            "MotorOptimizer must fall back to valid parameter count when initial array is empty.");
        Assert(MotorPolicy.FormatSection(new float[2], -1, 5) == "" &&
               MotorPolicy.FormatSection(new float[2], 1, 10) == "0",
            "MotorPolicy.FormatSection must clamp bounds safely.");

        // 6) NavigationModel.HasValidSettings 비정상 enum 거부
        var badNav = new NavigationModel
        {
            hasSettings = true,
            savedSettings = new SimulationView.NavigationPreferences
            {
                version = 1,
                learning = (LearningMethod)99,
                search = SearchMethod.AStar,
                values = new string[SimulationView.NavigationFields.Length]
            }
        };
        Assert(!badNav.HasValidSettings(), "NavigationModel.HasValidSettings must reject invalid LearningMethod enum.");
    }

    static void CopyDirectoryRecursive(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (string file in Directory.GetFiles(sourceDir))
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), true);
        foreach (string dir in Directory.GetDirectories(sourceDir))
            CopyDirectoryRecursive(dir, Path.Combine(targetDir, Path.GetFileName(dir)));
    }

    static bool ArraysEqual(float[] a, float[] b, float eps = 1e-6f)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (Mathf.Abs(a[i] - b[i]) > eps) return false;
        return true;
    }
}
