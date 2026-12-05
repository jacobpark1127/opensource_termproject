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
                policy.Observe(obs, action, reward, nextObs, done);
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
                policy.Observe(obs, action, shaped, nextObs, done);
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
