using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class SimulationView
{
    // 이름 입력 모달 (모델 저장 · 리더보드 등록 공용)
    RectTransform nameInputModal;
    Text nameModalTitle, nameModalSubtitle, nameModalError, nameModalSaveText;
    InputField nameModalInput;
    Func<string, bool> nameModalSubmit;

    // 다중 모델 · 맵 선택 · 삭제 목록 모달
    RectTransform modelListModal, modelListContent;
    Text modelListTitle, modelListSubtitle, modelListStatus;
    Button modelListResetBtn;
    ResetDataCategory modelListResetCategory;
    Action modelListRefresh;
    Action modelListResetAction;

    // 항목별 저장 데이터 초기화 모달 (6개 항목)
    RectTransform dataResetModal;
    Text dataResetStatus;
    readonly Text[] dataResetCountLabels = new Text[6];
    readonly Button[] dataResetButtons = new Button[6];

    // 우측 상단 트로피 버튼 & 비차단(Non-blocking) 플로팅 리더보드 창
    Button trophyButton;
    Image trophyBtnBg, trophyIconImg;
    RectTransform leaderboardWindow, leaderboardListContent;
    Button[] leaderboardCharTabs;
    Button leaderboardResetBtn;
    CharacterKind leaderboardTabChar = CharacterKind.Technyong;
    Text leaderboardStatusText;
    bool leaderboardOpen;

    // 우측 상단 전체화면 ↔ 창 모드 전환 버튼 (전 화면 상시 표시)
    Button fullscreenButton;
    Image fullscreenBtnBg, fullscreenIconImg;
    TooltipTrigger fullscreenTooltipTrigger;

    // 설정창 현재 선택 모델 라벨 및 선택 버튼
    Text motorSelectedModelLabel, courseWalkModelLabel, courseJumpModelLabel, courseNavModelLabel;
    Button motorPickModelBtn, courseWalkPickBtn, courseJumpPickBtn;
    RectTransform courseLearnedAiGroup;
    Button courseResLeaderboardBtn;

    void BuildLibraryAndLeaderboard(RectTransform root, SimulationApp app, MotorSimulation motor)
    {
        BuildNameInputModal(root);
        BuildModelListModal(root);
        BuildDataResetModal(root);
        BuildLeaderboardUi(root);
    }

    // ==================== 1. 이름 입력 모달 ====================

    void BuildNameInputModal(RectTransform root)
    {
        nameInputModal = Box(root, "Name input overlay", new Color(.03f, .035f, .045f, .78f));
        Fill(nameInputModal);
        var card = CenteredCard(nameInputModal, "Name input card", 460, 10, 26, out _);

        nameModalTitle = Label(card, "모델 저장", 21, 28, ink, TextAnchor.MiddleCenter, bold: true);
        nameModalSubtitle = Label(card, "저장할 이름을 입력하세요.", 13, 0, muted, TextAnchor.MiddleCenter, lineSpacing: 1.25f);
        UiKit.AddDivider(card);

        nameModalInput = Input(card, "", "예: 테크뇽_걷기_01", 38);
        nameModalError = Label(card, "", 12, 0, new Color(.96f, .64f, .62f), TextAnchor.MiddleCenter);

        var row = Row(card, 10);
        nameModalSaveText = MakeButton(row, "저장", () =>
        {
            if (nameModalSubmit == null) return;
            if (nameModalSubmit(nameModalInput.text))
            {
                nameModalSubmit = null;
                nameInputModal.gameObject.SetActive(false);
            }
        }, true, 40).GetComponentInChildren<Text>();
        MakeButton(row, "취소", () =>
        {
            nameModalSubmit = null;
            nameInputModal.gameObject.SetActive(false);
        }, false, 40);

        nameInputModal.gameObject.SetActive(false);
    }

    public void OpenNameInputModal(string title, string subtitle, string defaultName, string saveCaption,
        Func<string, bool> onSubmit)
    {
        tooltip?.Hide();
        nameModalTitle.text = title;
        nameModalSubtitle.text = subtitle;
        nameModalInput.text = defaultName ?? "";
        nameModalError.text = "";
        nameModalSaveText.text = string.IsNullOrEmpty(saveCaption) ? "저장" : saveCaption;
        nameModalSubmit = onSubmit;
        SyncLayerOrder();
        OpenCard(nameInputModal);
    }

    void SetNameModalError(string message)
    {
        nameModalError.text = message ?? "";
        if (nameModalTitle != null && nameModalTitle.transform.parent is RectTransform card)
            RebuildLayout(card);
        UpdateLayout();
    }

    public void PromptSaveMotorModel(Action<string> onSaved = null)
    {
        string suggestion = motor.SuggestLastTrainedModelName();
        OpenNameInputModal(
            "물리 학습 모델 저장",
            "원하는 이름으로 여러 모델을 보관하고 목록에서 선택할 수 있습니다.",
            suggestion,
            "저장",
            raw =>
            {
                string clean = ModelLibrary.SanitizeName(raw);
                if (string.IsNullOrEmpty(clean))
                {
                    SetNameModalError("유효한 모델 이름을 입력하세요. (특수문자 제외)");
                    return false;
                }
                if (motor.LastTrainedModelNameExists(clean))
                {
                    nameInputModal.gameObject.SetActive(false);
                    ConfirmThree(
                        $"'{clean}' 이름의 모델이 이미 있습니다.\n덮어쓰시겠습니까?",
                        "덮어쓰기",
                        "새 이름으로 저장 (자동 번호)",
                        "취소",
                        onPrimary: () =>
                        {
                            if (motor.SaveLastTrainedModelNamed(clean, overwrite: true, out string msg, out _))
                                onSaved?.Invoke(msg);
                            else
                                Confirm(msg, "확인", "닫기", null);
                        },
                        onSecondary: () =>
                        {
                            if (motor.SaveLastTrainedModelNamed(clean, overwrite: false, out string msg, out _))
                                onSaved?.Invoke(msg);
                            else
                                Confirm(msg, "확인", "닫기", null);
                        });
                    return true;
                }
                if (motor.SaveLastTrainedModelNamed(clean, overwrite: false, out string okMsg, out _))
                {
                    onSaved?.Invoke(okMsg);
                    return true;
                }
                SetNameModalError(okMsg);
                return false;
            });
    }

    public void PromptSaveNavigationModel(Action<string> onSaved = null)
    {
        string suggestion = app.SuggestNavigationModelName();
        OpenNameInputModal(
            "길찾기 AI 모델 저장",
            "원하는 이름으로 길찾기 정책과 현재 길찾기 맵을 함께 저장하고 불러올 수 있습니다.",
            suggestion,
            "저장",
            raw =>
            {
                string clean = ModelLibrary.SanitizeName(raw);
                if (string.IsNullOrEmpty(clean))
                {
                    SetNameModalError("유효한 모델 이름을 입력하세요. (특수문자 제외)");
                    return false;
                }
                if (app.NavigationModelNameExists(clean))
                {
                    nameInputModal.gameObject.SetActive(false);
                    ConfirmThree(
                        $"'{clean}' 이름의 길찾기 모델이 이미 있습니다.\n덮어쓰시겠습니까?",
                        "덮어쓰기",
                        "새 이름으로 저장 (자동 번호)",
                        "취소",
                        onPrimary: () =>
                        {
                            if (app.SaveNavigationNamed(clean, overwrite: true, out string msg))
                                onSaved?.Invoke(msg);
                            else
                                Confirm(msg, "확인", "닫기", null);
                        },
                        onSecondary: () =>
                        {
                            if (app.SaveNavigationNamed(clean, overwrite: false, out string msg))
                                onSaved?.Invoke(msg);
                            else
                                Confirm(msg, "확인", "닫기", null);
                        });
                    return true;
                }
                if (app.SaveNavigationNamed(clean, overwrite: false, out string okMsg))
                {
                    onSaved?.Invoke(okMsg);
                    return true;
                }
                SetNameModalError(okMsg);
                return false;
            });
    }

    public void PromptSaveMotorSettings(MotorTask kind, Action<string> onSaved = null)
    {
        string suggestion = motor.SuggestMotorSettingsName(kind);
        string taskLabel = kind == MotorTask.Walk ? "걷기" : "점프";
        OpenNameInputModal(
            $"{taskLabel} 설정 저장",
            "현재 학습 설정(보상·초기값·옵션)을 통합 저장소에 이름으로 저장합니다.",
            suggestion,
            "저장",
            raw =>
            {
                string clean = ModelLibrary.SanitizeName(raw);
                if (string.IsNullOrEmpty(clean))
                {
                    SetNameModalError("유효한 이름을 입력하세요. (특수문자 제외)");
                    return false;
                }
                if (motor.MotorEntryNameExists(kind, clean))
                {
                    nameInputModal.gameObject.SetActive(false);
                    ConfirmThree(
                        $"'{clean}' 이름의 항목이 이미 있습니다.\n덮어쓰시겠습니까?",
                        "덮어쓰기",
                        "새 이름으로 저장 (자동 번호)",
                        "취소",
                        onPrimary: () =>
                        {
                            if (motor.SaveMotorSettingsNamed(kind, clean, overwrite: true, out string msg))
                                onSaved?.Invoke(msg);
                            else
                                Confirm(msg, "확인", "닫기", null);
                        },
                        onSecondary: () =>
                        {
                            if (motor.SaveMotorSettingsNamed(kind, clean, overwrite: false, out string msg))
                                onSaved?.Invoke(msg);
                            else
                                Confirm(msg, "확인", "닫기", null);
                        });
                    return true;
                }
                if (motor.SaveMotorSettingsNamed(kind, clean, overwrite: false, out string okMsg))
                {
                    onSaved?.Invoke(okMsg);
                    return true;
                }
                SetNameModalError(okMsg);
                return false;
            });
    }

    public void PromptSaveNavigationSettings(Action<string> onSaved = null)
    {
        string suggestion = app.SuggestNavigationSettingsName();
        OpenNameInputModal(
            "길찾기 설정 저장",
            "현재 길찾기 AI 설정값과 길찾기 맵을 통합 저장소에 이름으로 함께 저장합니다.",
            suggestion,
            "저장",
            raw =>
            {
                string clean = ModelLibrary.SanitizeName(raw);
                if (string.IsNullOrEmpty(clean))
                {
                    SetNameModalError("유효한 이름을 입력하세요. (특수문자 제외)");
                    return false;
                }
                if (app.NavigationModelNameExists(clean))
                {
                    nameInputModal.gameObject.SetActive(false);
                    ConfirmThree(
                        $"'{clean}' 이름의 항목이 이미 있습니다.\n덮어쓰시겠습니까?",
                        "덮어쓰기",
                        "새 이름으로 저장 (자동 번호)",
                        "취소",
                        onPrimary: () =>
                        {
                            if (app.SaveNavigationSettingsNamed(clean, overwrite: true, out string msg))
                                onSaved?.Invoke(msg);
                            else
                                Confirm(msg, "확인", "닫기", null);
                        },
                        onSecondary: () =>
                        {
                            if (app.SaveNavigationSettingsNamed(clean, overwrite: false, out string msg))
                                onSaved?.Invoke(msg);
                            else
                                Confirm(msg, "확인", "닫기", null);
                        });
                    return true;
                }
                if (app.SaveNavigationSettingsNamed(clean, overwrite: false, out string okMsg))
                {
                    onSaved?.Invoke(okMsg);
                    return true;
                }
                SetNameModalError(okMsg);
                return false;
            });
    }

    public void PromptSaveLeaderboard(Action<string> onSaved = null)
    {
        string suggestion = motor.SuggestCourseLeaderboardName();
        string charName = motor.LastCourseCharacter == CharacterKind.Human ? "사람" : "테크뇽";
        OpenNameInputModal(
            "리더보드에 기록 저장",
            $"{charName} 캐릭터 상위 5위 완주 기록과 사용된 모델 조합을 함께 저장합니다.",
            suggestion,
            "리더보드 등록",
            raw =>
            {
                string clean = ModelLibrary.SanitizeName(raw);
                if (string.IsNullOrEmpty(clean))
                {
                    SetNameModalError("유효한 기록 이름을 입력하세요.");
                    return false;
                }
                if (motor.TryPreviewLeaderboardEviction(out var evicted))
                {
                    nameInputModal.gameObject.SetActive(false);
                    ConfirmThree(
                        $"새 기록 등록으로 5위 기록 '{evicted.recordName}'({evicted.timeSeconds:F2}초)이(가) 리더보드에서 밀려납니다.\n이 기록의 모델·설정·맵을 내 저장소에 따로 저장해 둘까요?",
                        "저장 후 등록",
                        "저장 안 하고 등록",
                        "취소",
                        onPrimary: () =>
                        {
                            OpenNameInputModal(
                                "밀려나는 5위 기록 백업 저장",
                                $"'{evicted.recordName}' 기록의 걷기·점프·길찾기 모델과 코스 맵을 저장할 이름을 확인하세요.",
                                evicted.recordName,
                                "백업 후 등록",
                                backupRaw =>
                                {
                                    string backupClean = ModelLibrary.SanitizeName(backupRaw);
                                    if (string.IsNullOrEmpty(backupClean))
                                    {
                                        SetNameModalError("유효한 백업 이름을 입력하세요. (특수문자 제외)");
                                        return false;
                                    }
                                    if (motor.SaveLastCourseToLeaderboard(clean, backupEvicted: true, out string msg, backupName: backupClean))
                                    {
                                        onSaved?.Invoke(msg);
                                        return true;
                                    }
                                    SetNameModalError(msg);
                                    return false;
                                });
                        },
                        onSecondary: () =>
                        {
                            if (motor.SaveLastCourseToLeaderboard(clean, backupEvicted: false, out string msg))
                                onSaved?.Invoke(msg);
                            else
                                Confirm(msg, "확인", "닫기", null);
                        });
                    return true;
                }
                if (motor.SaveLastCourseToLeaderboard(clean, backupEvicted: false, out string directMsg))
                {
                    onSaved?.Invoke(directMsg);
                    return true;
                }
                SetNameModalError(directMsg);
                return false;
            });
    }

    public void PromptExportLeaderboardEntry(LeaderboardEntry entry, Action<string> onSaved = null)
    {
        if (entry == null) return;
        OpenNameInputModal(
            "내 저장소에 따로 저장",
            $"'{entry.recordName}' 기록의 모델·설정·코스 맵을 일반 로컬 저장소에 독립 복사합니다.\n이후 리더보드에서 밀려나거나 초기화해도 유지됩니다.",
            entry.recordName,
            "따로 저장",
            raw =>
            {
                string clean = ModelLibrary.SanitizeName(raw);
                if (string.IsNullOrEmpty(clean))
                {
                    SetNameModalError("유효한 저장 이름을 입력하세요. (특수문자 제외)");
                    return false;
                }
                if (ModelLibrary.ExportLeaderboardEntryToLibrary(clean, entry, out string summary))
                {
                    if (leaderboardStatusText != null)
                    {
                        leaderboardStatusText.text = summary;
                        leaderboardStatusText.color = new Color(.56f, .90f, .73f);
                    }
                    RebuildLayout(leaderboardWindow);
                    RefreshSelectedModelLabels();
                    RefreshDataResetModal();
                    onSaved?.Invoke(summary);
                    return true;
                }
                SetNameModalError(summary);
                return false;
            });
    }

    public void PromptSaveMap(MapOriginKind origin, Action<string> onSaved = null)
    {
        string suggestion = origin == MapOriginKind.Course
            ? motor.SuggestCourseMapName()
            : app.SuggestNavigationMapName();
        string title = origin == MapOriginKind.Course ? "코스 맵 저장" : "길찾기 맵 저장";
        OpenNameInputModal(
            title,
            "현재 편집 중인 맵과 장애물 배치를 이름으로 저장합니다. 여러 맵을 보관하고 목록에서 불러올 수 있습니다.",
            suggestion,
            "저장",
            raw =>
            {
                string clean = ModelLibrary.SanitizeName(raw);
                if (string.IsNullOrEmpty(clean))
                {
                    SetNameModalError("유효한 맵 이름을 입력하세요. (특수문자 제외)");
                    return false;
                }
                Func<bool, string> runSave = overwrite =>
                {
                    bool saved = origin == MapOriginKind.Course
                        ? motor.SaveCourseMapNamed(clean, overwrite, out string m)
                        : app.SaveNavigationMapNamed(clean, overwrite, out m);
                    if (saved) onSaved?.Invoke(m);
                    return saved ? null : m;
                };
                if (ModelLibrary.MapNameExists(clean))
                {
                    nameInputModal.gameObject.SetActive(false);
                    ConfirmThree(
                        $"'{clean}' 이름의 맵이 이미 있습니다.\n덮어쓰시겠습니까?",
                        "덮어쓰기",
                        "새 이름으로 저장 (자동 번호)",
                        "취소",
                        onPrimary: () =>
                        {
                            string e = runSave(true);
                            if (!string.IsNullOrEmpty(e)) Confirm(e, "확인", "닫기", null);
                        },
                        onSecondary: () =>
                        {
                            string e = runSave(false);
                            if (!string.IsNullOrEmpty(e)) Confirm(e, "확인", "닫기", null);
                        });
                    return true;
                }
                string err = runSave(false);
                if (err == null) return true;
                SetNameModalError(err);
                return false;
            });
    }

    // ==================== 2. 다중 모델 · 맵 목록 선택 · 삭제 모달 ====================

    void BuildModelListModal(RectTransform root)
    {
        modelListModal = Box(root, "Model list overlay", new Color(.03f, .035f, .045f, .78f));
        Fill(modelListModal);
        var card = CenteredCard(modelListModal, "Model list card", 520, 10, 24, out _);

        modelListTitle = Label(card, "통합 저장 목록", 21, 28, ink, TextAnchor.MiddleCenter, bold: true);
        modelListSubtitle = Label(card, "학습 모델 · 수동 설정 · 리더보드 항목을 선택해 설정과 모델을 함께 불러옵니다.", 12, 18, muted, TextAnchor.MiddleCenter);
        UiKit.AddDivider(card);

        var listBox = RoundedBox(card, "ModelListBox", UiKit.CardInset);
        UiKit.AddBorder(listBox, UiKit.CardBorder);
        var boxLe = listBox.gameObject.AddComponent<LayoutElement>();
        boxLe.minHeight = boxLe.preferredHeight = 290f;
        boxLe.flexibleHeight = 0f;

        modelListContent = ScrollContent(listBox, 4f);
        Vertical(modelListContent, 6);
        modelListContent.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(8, 12, 8, 8);

        modelListStatus = Label(card, "", 12, 0, muted, TextAnchor.MiddleCenter);
        var footerRow = Row(card, 8);
        modelListResetBtn = MakeButton(footerRow, "목록 전체 초기화", () =>
        {
            modelListResetAction?.Invoke();
        }, false, 38, fontSizeOverride: 13);
        UiKit.StyleButton(modelListResetBtn, false, customBase: new Color(.36f, .16f, .18f, 1f));
        MakeButton(footerRow, "닫기", () => modelListModal.gameObject.SetActive(false), false, 38);

        modelListModal.gameObject.SetActive(false);
    }

    public void OpenMotorModelPicker(MotorTask kind, bool forCourse = false)
    {
        tooltip?.Hide();
        var targetChar = app.CurrentCharacter;
        string taskName = kind == MotorTask.Walk ? "걷기" : "점프";
        string charName = targetChar == CharacterKind.Human ? "사람" : "테크뇽";
        modelListResetCategory = kind == MotorTask.Walk ? ResetDataCategory.Walk : ResetDataCategory.Jump;
        modelListTitle.text = forCourse
            ? $"{charName} · 최종 코스용 {taskName} 모델"
            : $"{charName} · {taskName} 통합 저장 목록";
        if (modelListSubtitle != null)
            modelListSubtitle.text = "학습 모델 · 수동 설정 · 리더보드 항목을 선택해 설정과 모델을 함께 불러옵니다.";
        if (modelListResetBtn != null) Caption(modelListResetBtn, $"{charName} 목록 전체 초기화");
        modelListStatus.text = "";

        modelListResetAction = () =>
        {
            Confirm(
                $"{charName}의 {taskName} 저장 데이터(학습 모델·설정)를 모두 삭제할까요?\n다른 캐릭터와 리더보드 기록은 유지되며, 삭제된 데이터는 복구할 수 없습니다.",
                "초기화",
                "취소",
                () =>
                {
                    app.ClearSavedMotorForCharacter(kind, targetChar, out string msg);
                    modelListStatus.text = msg;
                    modelListStatus.color = muted;
                    modelListRefresh?.Invoke();
                });
        };

        modelListRefresh = () =>
        {
            var entries = ModelLibrary.ListUnifiedMotorEntries(kind, targetChar, requireTrainedModel: forCourse);
            if (modelListResetBtn != null)
                modelListResetBtn.interactable = ModelLibrary.CountSavedMotorData(kind, targetChar) > 0;
            PopulateModelList(entries,
                onSelect: entry =>
                {
                    Action applyAction = () =>
                    {
                        if (motor.SelectSavedMotorModel(kind, entry, out string msg, restoreSettings: !forCourse))
                        {
                            if (forCourse)
                            {
                                if (kind == MotorTask.Walk) SetCourseWalkSource(MotorSource.Learned);
                                else SetCourseJumpSource(MotorSource.Learned);
                            }
                            else if (entry.hasModel)
                            {
                                SetMotorDemoSource(MotorSource.Learned);
                            }
                            modelListModal.gameObject.SetActive(false);
                        }
                        else
                        {
                            modelListStatus.text = msg;
                            modelListStatus.color = new Color(.96f, .64f, .62f);
                        }
                    };

                    if (forCourse)
                    {
                        applyAction();
                    }
                    else
                    {
                        Confirm(
                            $"'{entry.name}' 항목을 불러오시겠습니까?\n불러오면 현재 설정된 값들이 저장된 값으로 변경됩니다.",
                            "불러오기",
                            "취소",
                            applyAction);
                    }
                },
                onDelete: entry =>
                {
                    ModelLibrary.DeleteModelEntry(entry);
                    motor.OnSavedModelDeleted(kind, targetChar, entry.name);
                    if (entry.kind == SavedEntryKind.Leaderboard) RefreshLeaderboardWindow();
                    modelListStatus.text = $"'{entry.name}' 항목을 삭제했습니다.";
                    modelListStatus.color = muted;
                    RefreshSelectedModelLabels();
                    modelListRefresh?.Invoke();
                });
        };

        modelListRefresh();
        SyncLayerOrder();
        OpenCard(modelListModal);
    }

    public void OpenNavigationModelPicker(bool forCourse)
    {
        tooltip?.Hide();
        modelListResetCategory = ResetDataCategory.Navigation;
        modelListTitle.text = forCourse ? "최종 코스용 길찾기 AI 모델 선택" : "길찾기 통합 저장 목록";
        if (modelListSubtitle != null)
            modelListSubtitle.text = "학습 모델 · 수동 설정 · 리더보드 항목을 선택해 설정과 모델을 함께 불러옵니다.";
        if (modelListResetBtn != null) Caption(modelListResetBtn, "목록 전체 초기화");
        modelListStatus.text = "";
        modelListResetAction = () =>
        {
            ConfirmResetCategory(modelListResetCategory, msg =>
            {
                modelListStatus.text = msg;
                modelListStatus.color = muted;
                modelListRefresh?.Invoke();
            });
        };

        modelListRefresh = () =>
        {
            var entries = ModelLibrary.ListUnifiedNavigationEntries(requireTrainedModel: forCourse);
            if (modelListResetBtn != null)
                modelListResetBtn.interactable = ModelLibrary.CountSavedData(modelListResetCategory) > 0;
            PopulateModelList(entries,
                onSelect: entry =>
                {
                    Action applyAction = () =>
                    {
                        bool ok = forCourse
                            ? app.SelectSavedNavigationForCourse(entry, out string msg)
                            : app.SelectSavedNavigationInSettings(entry, out msg);
                        if (ok)
                        {
                            if (forCourse) SetCourseNavMode(CourseNavMode.LearnedAi);
                            modelListModal.gameObject.SetActive(false);
                        }
                        else
                        {
                            modelListStatus.text = msg;
                            modelListStatus.color = new Color(.96f, .64f, .62f);
                        }
                    };

                    if (forCourse)
                    {
                        applyAction();
                    }
                    else
                    {
                        Confirm(
                            $"'{entry.name}' 항목을 불러오시겠습니까?\n불러오면 현재 설정값과 길찾기 맵이 저장된 내용으로 변경됩니다.",
                            "불러오기",
                            "취소",
                            applyAction);
                    }
                },
                onDelete: entry =>
                {
                    ModelLibrary.DeleteModelEntry(entry);
                    app.OnSavedNavigationModelDeleted(entry.name);
                    if (entry.kind == SavedEntryKind.Leaderboard) RefreshLeaderboardWindow();
                    modelListStatus.text = $"'{entry.name}' 항목을 삭제했습니다.";
                    modelListStatus.color = muted;
                    RefreshSelectedModelLabels();
                    modelListRefresh?.Invoke();
                });
        };

        modelListRefresh();
        SyncLayerOrder();
        OpenCard(modelListModal);
    }

    void PopulateModelList(List<SavedModelEntry> entries, Action<SavedModelEntry> onSelect, Action<SavedModelEntry> onDelete)
    {
        for (int i = modelListContent.childCount - 1; i >= 0; i--)
        {
            var child = modelListContent.GetChild(i).gameObject;
            child.SetActive(false);
            child.transform.SetParent(null, false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(child);
            else UnityEngine.Object.DestroyImmediate(child);
        }

        if (entries == null || entries.Count == 0)
        {
            Label(modelListContent, "저장된 항목이 아직 없습니다.\n'설정 저장', 학습 완료 후 저장, 또는 리더보드 등록으로 추가해 보세요.",
                13, 0, muted, TextAnchor.MiddleCenter, lineSpacing: 1.35f);
        }
        else
        {
            foreach (var entry in entries)
            {
                var captured = entry;
                var row = Rect(modelListContent, "ModelRow_" + captured.name);
                var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.spacing = 6;
                hlg.childControlWidth = hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;
                hlg.childAlignment = TextAnchor.MiddleLeft;
                var rowLe = row.gameObject.AddComponent<LayoutElement>();
                rowLe.minHeight = 52f;
                rowLe.flexibleHeight = 0f;

                var selectRect = RoundedBox(row, "SelectModel_" + captured.name, Color.white);
                UiKit.AddBorder(selectRect, UiKit.CardBorder);
                selectRect.gameObject.AddComponent<RectMask2D>();
                var selLe = selectRect.gameObject.AddComponent<LayoutElement>();
                selLe.minHeight = 52f;
                selLe.flexibleWidth = 1f;
                var selBtn = selectRect.gameObject.AddComponent<Button>();
                selBtn.targetGraphic = selectRect.GetComponent<Image>();
                UiKit.StyleButton(selBtn, false);
                selBtn.onClick.AddListener(() => onSelect(captured));

                var tv = selectRect.gameObject.AddComponent<VerticalLayoutGroup>();
                tv.padding = new RectOffset(10, 10, 7, 7);
                tv.spacing = 3;
                tv.childControlWidth = tv.childControlHeight = true;
                tv.childForceExpandWidth = true;
                tv.childForceExpandHeight = false;
                tv.childAlignment = TextAnchor.MiddleLeft;
                Label(selectRect, $"{captured.SourceTag}  {captured.name}", 13, 0, ink, TextAnchor.UpperLeft, bold: true, lineSpacing: 1.2f);
                string sub = string.IsNullOrEmpty(captured.savedAt)
                    ? captured.summary
                    : $"{captured.summary}  ·  {captured.savedAt}";
                Label(selectRect, sub, 11, 0, muted, TextAnchor.UpperLeft, lineSpacing: 1.2f);

                if (captured.kind != SavedEntryKind.Leaderboard)
                {
                    var delBtn = MakeButton(row, "삭제", () => onDelete(captured), false, 38, fontSizeOverride: 12);
                    UiKit.StyleButton(delBtn, false, customBase: new Color(.36f, .16f, .18f, 1f));
                    var delLe = delBtn.GetComponent<LayoutElement>();
                    delLe.minWidth = delLe.preferredWidth = 56f;
                    delLe.flexibleWidth = 0f;
                }
            }
        }

        RebuildLayout(modelListContent);
        var sr = modelListContent.GetComponentInParent<ScrollRect>();
        if (sr != null)
        {
            sr.StopMovement();
            sr.content.anchoredPosition = Vector2.zero;
        }
    }

    public void OpenMapPicker(bool forCourse)
    {
        tooltip?.Hide();
        modelListResetCategory = ResetDataCategory.Maps;
        modelListTitle.text = forCourse ? "저장된 맵 목록 (최종 코스)" : "저장된 맵 목록 (길찾기)";
        if (modelListSubtitle != null)
            modelListSubtitle.text = "저장된 맵을 클릭하면 현재 편집 중인 맵으로 불러옵니다. ([길찾기] · [코스] · [리더보드] · [길찾기 AI] 통합 목록)";
        if (modelListResetBtn != null) Caption(modelListResetBtn, "맵 목록 전체 초기화");
        modelListStatus.text = "";
        modelListResetAction = () =>
        {
            ConfirmResetCategory(modelListResetCategory, msg =>
            {
                modelListStatus.text = msg;
                modelListStatus.color = muted;
                modelListRefresh?.Invoke();
            });
        };

        modelListRefresh = () =>
        {
            var entries = ModelLibrary.ListSavedMaps(includeLeaderboard: true);
            if (modelListResetBtn != null)
                modelListResetBtn.interactable = ModelLibrary.CountSavedData(ResetDataCategory.Maps) > 0;
            PopulateMapList(entries,
                onSelect: entry =>
                {
                    Confirm(
                        $"'{entry.name}' 맵을 불러오시겠습니까?\n현재 편집 중인 맵은 선택한 맵으로 교체됩니다.",
                        "불러오기",
                        "취소",
                        () =>
                        {
                            bool ok = forCourse
                                ? motor.LoadSavedCourseMap(entry, out string msg)
                                : app.LoadSavedNavigationMap(entry, out msg);
                            if (ok)
                            {
                                modelListModal.gameObject.SetActive(false);
                            }
                            else
                            {
                                modelListStatus.text = msg;
                                modelListStatus.color = new Color(.96f, .64f, .62f);
                            }
                        });
                },
                onDelete: entry =>
                {
                    ModelLibrary.DeleteSavedMapEntry(entry);
                    modelListStatus.text = $"'{entry.name}' 맵을 삭제했습니다.";
                    modelListStatus.color = muted;
                    RefreshDataResetModal();
                    modelListRefresh?.Invoke();
                });
        };

        modelListRefresh();
        SyncLayerOrder();
        OpenCard(modelListModal);
    }

    void PopulateMapList(List<SavedMapEntry> entries, Action<SavedMapEntry> onSelect, Action<SavedMapEntry> onDelete)
    {
        for (int i = modelListContent.childCount - 1; i >= 0; i--)
        {
            var child = modelListContent.GetChild(i).gameObject;
            child.SetActive(false);
            child.transform.SetParent(null, false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(child);
            else UnityEngine.Object.DestroyImmediate(child);
        }

        if (entries == null || entries.Count == 0)
        {
            Label(modelListContent, "저장된 맵이 아직 없습니다.\n맵 편집에서 '맵 저장' 또는 '코스 맵 저장'으로 이름을 지정해 저장해 보세요.",
                13, 0, muted, TextAnchor.MiddleCenter, lineSpacing: 1.35f);
        }
        else
        {
            foreach (var entry in entries)
            {
                var captured = entry;
                var row = Rect(modelListContent, "MapRow_" + captured.name);
                var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.spacing = 6;
                hlg.childControlWidth = hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;
                hlg.childAlignment = TextAnchor.MiddleLeft;
                var rowLe = row.gameObject.AddComponent<LayoutElement>();
                rowLe.minHeight = 52f;
                rowLe.flexibleHeight = 0f;

                var selectRect = RoundedBox(row, "SelectMap_" + captured.name, Color.white);
                UiKit.AddBorder(selectRect, UiKit.CardBorder);
                selectRect.gameObject.AddComponent<RectMask2D>();
                var selLe = selectRect.gameObject.AddComponent<LayoutElement>();
                selLe.minHeight = 52f;
                selLe.flexibleWidth = 1f;
                var selBtn = selectRect.gameObject.AddComponent<Button>();
                selBtn.targetGraphic = selectRect.GetComponent<Image>();
                UiKit.StyleButton(selBtn, false);
                selBtn.onClick.AddListener(() => onSelect(captured));

                var tv = selectRect.gameObject.AddComponent<VerticalLayoutGroup>();
                tv.padding = new RectOffset(10, 10, 7, 7);
                tv.spacing = 3;
                tv.childControlWidth = tv.childControlHeight = true;
                tv.childForceExpandWidth = true;
                tv.childForceExpandHeight = false;
                tv.childAlignment = TextAnchor.MiddleLeft;
                Label(selectRect, $"{captured.SourceTag}  {captured.name}", 13, 0, ink, TextAnchor.UpperLeft, bold: true, lineSpacing: 1.2f);
                string meta = $"{captured.width}×{captured.depth} · 장애물 {captured.obstacleCount}개 · 허들 {captured.hurdleCount}개";
                string sub = string.IsNullOrEmpty(captured.savedAt)
                    ? (captured.isLegacy ? $"{meta} · 기존 저장" : meta)
                    : $"{meta} · {captured.savedAt}";
                Label(selectRect, sub, 11, 0, muted, TextAnchor.UpperLeft, lineSpacing: 1.2f);

                var delBtn = MakeButton(row, "삭제", () => onDelete(captured), false, 38, fontSizeOverride: 12);
                if (captured.IsReadOnlySource)
                {
                    delBtn.interactable = false;
                    UiKit.StyleButton(delBtn, false, customBase: new Color(.22f, .24f, .28f, .7f));
                }
                else
                {
                    UiKit.StyleButton(delBtn, false, customBase: new Color(.36f, .16f, .18f, 1f));
                }
                var delLe = delBtn.GetComponent<LayoutElement>();
                delLe.minWidth = delLe.preferredWidth = 56f;
                delLe.flexibleWidth = 0f;
            }
        }

        RebuildLayout(modelListContent);
        var sr = modelListContent.GetComponentInParent<ScrollRect>();
        if (sr != null)
        {
            sr.StopMovement();
            sr.content.anchoredPosition = Vector2.zero;
        }
    }

    public void RefreshSelectedModelLabels()
    {
        if (motor == null || app == null) return;

        // 걷기 · 점프 학습 화면 시연 버전 동기화
        bool motorLearned = MotorDemoSource == MotorSource.Learned;
        if (motorSelectedModelLabel != null)
        {
            var kind = previousMotorTask ?? motor.CurrentTask;
            string kindTxt = kind == MotorTask.Walk ? "걷기" : "점프";
            motorSelectedModelLabel.text = motorLearned
                ? $"선택된 {kindTxt} 모델: {motor.SelectedMotorModelLabel(kind)}"
                : $"선택된 {kindTxt} 모델: 기본 추천 버전";
        }
        if (motorPickModelBtn != null)
            motorPickModelBtn.gameObject.SetActive(motorLearned);

        // 최종 장애물 달리기: 걷기 방식 동기화
        bool walkLearned = CourseWalkSource == MotorSource.Learned;
        if (courseWalkModelLabel != null)
            courseWalkModelLabel.text = walkLearned
                ? $"선택된 걷기 모델: {motor.SelectedMotorModelLabel(MotorTask.Walk)}"
                : "선택된 걷기 모델: 기본 추천 버전";
        if (courseWalkPickBtn != null)
            courseWalkPickBtn.gameObject.SetActive(walkLearned);

        // 최종 장애물 달리기: 점프 방식 동기화
        bool jumpLearned = CourseJumpSource == MotorSource.Learned;
        if (courseJumpModelLabel != null)
            courseJumpModelLabel.text = jumpLearned
                ? $"선택된 점프 모델: {motor.SelectedMotorModelLabel(MotorTask.Jump)}"
                : "선택된 점프 모델: 기본 추천 버전";
        if (courseJumpPickBtn != null)
            courseJumpPickBtn.gameObject.SetActive(jumpLearned);

        // 길찾기 학습 화면 시연 버전 동기화
        bool navLearnedDemo = NavDemoSource == MotorSource.Learned;
        if (navSelectedModelLabel != null)
            navSelectedModelLabel.text = navLearnedDemo
                ? $"선택된 길찾기 모델: {app.SelectedNavigationModelLabel}"
                : "선택된 길찾기 모델: 기본 추천 버전";
        if (navPickModelBtn != null)
            navPickModelBtn.gameObject.SetActive(UsesLearning && navLearnedDemo);

        // 최종 장애물 달리기: 길찾기 방식 동기화 (사용자 AI 선택 시에만 노출)
        bool navLearned = CourseNavigationMode == CourseNavMode.LearnedAi;
        if (courseLearnedAiGroup != null)
            courseLearnedAiGroup.gameObject.SetActive(navLearned);
        if (courseNavModelLabel != null && navLearned)
            courseNavModelLabel.text = $"선택된 길찾기 모델: {app.SelectedNavigationModelLabel}";

        if (motorScrollContent != null && motorPanel != null && motorPanel.gameObject.activeInHierarchy)
            RebuildLayout(motorScrollContent);
        if (algorithmForm != null && settings != null && settings.gameObject.activeInHierarchy)
            RebuildLayout(algorithmForm);
    }

    // ==================== 3. 우측 상단 트로피 버튼 & 비차단 플로팅 리더보드 ====================

    void BuildLeaderboardUi(RectTransform root)
    {
        // 우측 상단 고정 트로피 아이콘 버튼 (40x38, cameraToolbar와 같은 상단 라인)
        var btnRect = RoundedBox(root, "TrophyButton", Color.white);
        UiKit.AddBorder(btnRect, UiKit.CardBorder);
        btnRect.anchorMin = btnRect.anchorMax = btnRect.pivot = new Vector2(1f, 1f);
        btnRect.anchoredPosition = new Vector2(-14f, -12f);
        btnRect.sizeDelta = new Vector2(40f, 38f);
        trophyBtnBg = btnRect.GetComponent<Image>();

        trophyButton = btnRect.gameObject.AddComponent<Button>();
        trophyButton.targetGraphic = trophyBtnBg;
        UiKit.StyleButton(trophyButton, false, customBase: UiKit.HudGlass);
        trophyButton.onClick.AddListener(ToggleLeaderboardWindow);

        var iconGo = new GameObject("TrophyIcon", typeof(RectTransform), typeof(Image));
        var iconRt = (RectTransform)iconGo.transform;
        iconRt.SetParent(btnRect, false);
        iconRt.anchorMin = iconRt.anchorMax = iconRt.pivot = new Vector2(.5f, .5f);
        iconRt.sizeDelta = new Vector2(22f, 22f);
        iconRt.anchoredPosition = Vector2.zero;
        trophyIconImg = iconGo.GetComponent<Image>();
        trophyIconImg.sprite = UiKit.TrophySprite;
        trophyIconImg.preserveAspect = true;
        trophyIconImg.color = new Color(.96f, .79f, .35f, 1f);
        trophyIconImg.raycastTarget = false;

        var tipTrigger = btnRect.gameObject.AddComponent<TooltipTrigger>();
        tipTrigger.Bind(tooltip, "최종 트랙 리더보드",
            "최종 장애물 달리기 캐릭터별 상위 5개 완주 기록을 확인하고 모델을 바로 불러옵니다.",
            badgeImage: null,
            shouldShow: () => !IsLeaderboardOpen,
            preferBelow: true);

        // 우측 상단 고정 전체화면 ↔ 창 모드 전환 버튼 (40x38, 트로피 버튼 왼쪽 옆 · 전 화면 상시 표시)
        var fsRect = RoundedBox(root, "FullscreenButton", Color.white);
        UiKit.AddBorder(fsRect, UiKit.CardBorder);
        fsRect.anchorMin = fsRect.anchorMax = fsRect.pivot = new Vector2(1f, 1f);
        fsRect.anchoredPosition = new Vector2(-14f, -12f);
        fsRect.sizeDelta = new Vector2(40f, 38f);
        fullscreenBtnBg = fsRect.GetComponent<Image>();

        fullscreenButton = fsRect.gameObject.AddComponent<Button>();
        fullscreenButton.targetGraphic = fullscreenBtnBg;
        UiKit.StyleButton(fullscreenButton, false, customBase: UiKit.HudGlass);
        fullscreenButton.onClick.AddListener(() =>
        {
            tooltip?.Hide();
            app.ToggleFullscreen();
        });

        var fsIconGo = new GameObject("FullscreenIcon", typeof(RectTransform), typeof(Image));
        var fsIconRt = (RectTransform)fsIconGo.transform;
        fsIconRt.SetParent(fsRect, false);
        fsIconRt.anchorMin = fsIconRt.anchorMax = fsIconRt.pivot = new Vector2(.5f, .5f);
        fsIconRt.sizeDelta = new Vector2(20f, 20f);
        fsIconRt.anchoredPosition = Vector2.zero;
        fullscreenIconImg = fsIconGo.GetComponent<Image>();
        fullscreenIconImg.preserveAspect = true;
        fullscreenIconImg.color = ink;
        fullscreenIconImg.raycastTarget = false;

        fullscreenTooltipTrigger = fsRect.gameObject.AddComponent<TooltipTrigger>();
        fullscreenTooltipTrigger.Bind(tooltip, "전체화면 전환 (F11 / Alt+Enter)",
            "모니터 해상도에 맞춰 전체화면으로 전환합니다.",
            badgeImage: null,
            shouldShow: null,
            preferBelow: true);
        RefreshFullscreenButtonVisual();

        // 트로피 바로 아래 비차단(Non-blocking) 플로팅 리더보드 창 (배경 딤 없음 · ModalOpen 제외)
        leaderboardWindow = RoundedBox(root, "FloatingLeaderboardWindow", UiKit.PanelBg);
        UiKit.AddBorder(leaderboardWindow, new Color(.36f, .40f, .47f, .92f));
        leaderboardWindow.anchorMin = leaderboardWindow.anchorMax = leaderboardWindow.pivot = new Vector2(1f, 1f);
        leaderboardWindow.anchoredPosition = new Vector2(-14f, -60f);
        leaderboardWindow.sizeDelta = new Vector2(384f, 452f);
        Vertical(leaderboardWindow, 8, 12);

        // 헤더 행: 트로피 아이콘 + 타이틀 + 접기 버튼
        var head = Rect(leaderboardWindow, "LeaderboardHeader");
        var headHlg = head.gameObject.AddComponent<HorizontalLayoutGroup>();
        headHlg.spacing = 8;
        headHlg.childControlWidth = headHlg.childControlHeight = true;
        headHlg.childForceExpandWidth = headHlg.childForceExpandHeight = false;
        headHlg.childAlignment = TextAnchor.MiddleLeft;
        var headLe = head.gameObject.AddComponent<LayoutElement>();
        headLe.minHeight = headLe.preferredHeight = 28f;
        headLe.flexibleHeight = 0f;

        var miniIconGo = new GameObject("MiniTrophy", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        miniIconGo.transform.SetParent(head, false);
        var miniLe = miniIconGo.GetComponent<LayoutElement>();
        miniLe.minWidth = miniLe.preferredWidth = 18f;
        miniLe.minHeight = miniLe.preferredHeight = 18f;
        miniLe.flexibleWidth = miniLe.flexibleHeight = 0f;
        var miniImg = miniIconGo.GetComponent<Image>();
        miniImg.sprite = UiKit.TrophySprite;
        miniImg.preserveAspect = true;
        miniImg.color = new Color(.96f, .79f, .35f, 1f);
        miniImg.raycastTarget = false;

        UiKit.CreateCrispText(head, font, "최종 트랙 리더보드 (TOP 5)", 14, 24f, ink, TextAnchor.MiddleLeft,
            bold: true, fillParent: false, flexibleWidth: 1f);

        var closeBtn = MakeButton(head, "접기", () => SetLeaderboardOpen(false), false, 26, fontSizeOverride: 12);
        var closeLe = closeBtn.GetComponent<LayoutElement>();
        closeLe.minWidth = closeLe.preferredWidth = 48f;
        closeLe.flexibleWidth = 0f;

        UiKit.AddDivider(leaderboardWindow);

        // 캐릭터별(테크뇽 | 사람) 리더보드 세그먼트 탭
        leaderboardCharTabs = Choices(leaderboardWindow, new[] { "테크뇽", "사람" },
            index => SelectLeaderboardTab((CharacterKind)index), segmented: true);
        var tabGroupRt = (RectTransform)leaderboardCharTabs[0].transform.parent;
        tabGroupRt.name = "LeaderboardCharTabs";
        var tabLe = tabGroupRt.gameObject.AddComponent<LayoutElement>();
        tabLe.minHeight = tabLe.preferredHeight = 36f;
        tabLe.flexibleHeight = 0f;
        Paint(leaderboardCharTabs, (int)leaderboardTabChar);

        var scrollWrap = RoundedBox(leaderboardWindow, "LeaderboardScrollWrap", UiKit.CardInset);
        UiKit.AddBorder(scrollWrap, UiKit.CardBorder);
        var swLe = scrollWrap.gameObject.AddComponent<LayoutElement>();
        swLe.minHeight = 96f;
        swLe.flexibleHeight = 1f;

        leaderboardListContent = ScrollContent(scrollWrap, 2f);
        Vertical(leaderboardListContent, 7);
        leaderboardListContent.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(8, 12, 8, 8);

        leaderboardStatusText = Label(leaderboardWindow, "시뮬레이션 진행 중에도 자유롭게 열고 닫을 수 있습니다.", 11, 0, muted, TextAnchor.MiddleLeft);

        leaderboardResetBtn = MakeButton(leaderboardWindow, "테크뇽 기록 초기화", () =>
        {
            var cat = leaderboardTabChar == CharacterKind.Human
                ? ResetDataCategory.LeaderboardHuman
                : ResetDataCategory.LeaderboardTechnyong;
            ConfirmResetCategory(cat, msg =>
            {
                leaderboardStatusText.text = msg;
                leaderboardStatusText.color = muted;
                RefreshLeaderboardWindow();
            });
        }, false, 30, fontSizeOverride: 12);
        UiKit.StyleButton(leaderboardResetBtn, false, customBase: new Color(.36f, .16f, .18f, 1f));

        trophyButton.gameObject.SetActive(false);
        leaderboardWindow.gameObject.SetActive(false);
    }

    // ==================== 4. 항목별 저장 데이터 초기화 모달 ====================

    static readonly string[] ResetCategoryTitles =
    {
        "리더보드 (테크뇽)",
        "리더보드 (사람)",
        "걷기 저장 데이터",
        "점프 저장 데이터",
        "길찾기 저장 데이터",
        "저장된 맵"
    };

    static string ResetConfirmPrompt(ResetDataCategory category)
    {
        switch (category)
        {
            case ResetDataCategory.LeaderboardTechnyong:
                return "테크뇽 리더보드 기록을 모두 삭제할까요?\n삭제된 데이터는 복구할 수 없습니다.";
            case ResetDataCategory.LeaderboardHuman:
                return "사람 리더보드 기록을 모두 삭제할까요?\n삭제된 데이터는 복구할 수 없습니다.";
            case ResetDataCategory.Walk:
                return "걷기 저장 데이터(학습 모델·설정)를 모두 삭제할까요?\n리더보드 기록은 유지되며, 삭제된 데이터는 복구할 수 없습니다.";
            case ResetDataCategory.Jump:
                return "점프 저장 데이터(학습 모델·설정)를 모두 삭제할까요?\n리더보드 기록은 유지되며, 삭제된 데이터는 복구할 수 없습니다.";
            case ResetDataCategory.Navigation:
                return "길찾기 저장 데이터(AI 모델·설정)를 모두 삭제할까요?\n리더보드 기록은 유지되며, 삭제된 데이터는 복구할 수 없습니다.";
            case ResetDataCategory.Maps:
                return "저장된 맵(길찾기·코스 맵 전체)을 모두 삭제할까요?\n삭제된 데이터는 복구할 수 없습니다.";
            default:
                return "선택한 저장 데이터를 초기화할까요?\n삭제된 데이터는 복구할 수 없습니다.";
        }
    }

    void BuildDataResetModal(RectTransform root)
    {
        dataResetModal = Box(root, "Data reset overlay", new Color(.03f, .035f, .045f, .78f));
        Fill(dataResetModal);
        var card = CenteredCard(dataResetModal, "Data reset card", 520, 7, 20, out _);

        Label(card, "저장 데이터 초기화", 20, 26, ink, TextAnchor.MiddleCenter, bold: true);
        Label(card, "초기화할 항목을 선택하세요. 선택한 항목만 삭제되며 다른 데이터는 유지됩니다.",
            12, 0, muted, TextAnchor.MiddleCenter, lineSpacing: 1.22f);
        UiKit.AddDivider(card);

        for (int i = 0; i < ResetCategoryTitles.Length; i++)
        {
            var cat = (ResetDataCategory)i;
            var row = RoundedBox(card, $"ResetRow_{cat}", UiKit.CardBg);
            UiKit.AddBorder(row, UiKit.CardBorder);
            var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(12, 10, 6, 6);
            hlg.spacing = 10;
            hlg.childControlWidth = hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            var rowLe = row.gameObject.AddComponent<LayoutElement>();
            rowLe.minHeight = rowLe.preferredHeight = 46f;
            rowLe.flexibleHeight = 0f;

            var infoCol = Rect(row, "InfoCol");
            var infoVlg = infoCol.gameObject.AddComponent<VerticalLayoutGroup>();
            infoVlg.spacing = 1;
            infoVlg.childControlWidth = true;
            infoVlg.childControlHeight = true;
            infoVlg.childForceExpandWidth = true;
            infoVlg.childForceExpandHeight = false;
            var infoLe = infoCol.gameObject.AddComponent<LayoutElement>();
            infoLe.flexibleWidth = 1f;

            Label(infoCol, ResetCategoryTitles[i], 13, 17, ink, TextAnchor.MiddleLeft, bold: true);
            dataResetCountLabels[i] = Label(infoCol, "비어 있음", 11, 15, muted, TextAnchor.MiddleLeft);

            var resetBtn = MakeButton(row, "초기화", () =>
            {
                ConfirmResetCategory(cat, msg =>
                {
                    if (dataResetStatus != null)
                    {
                        dataResetStatus.text = msg;
                        dataResetStatus.color = new Color(.78f, .88f, 1f);
                    }
                    RefreshDataResetModal();
                });
            }, false, 30, fontSizeOverride: 12);
            UiKit.StyleButton(resetBtn, false, customBase: new Color(.36f, .16f, .18f, 1f));
            var btnLe = resetBtn.GetComponent<LayoutElement>();
            btnLe.minWidth = btnLe.preferredWidth = 68f;
            btnLe.flexibleWidth = 0f;
            dataResetButtons[i] = resetBtn;
        }

        dataResetStatus = Label(card, "", 12, 0, muted, TextAnchor.MiddleCenter);
        MakeButton(card, "닫기", () => dataResetModal.gameObject.SetActive(false), false, 36);

        dataResetModal.gameObject.SetActive(false);
    }

    public void OpenDataResetModal()
    {
        tooltip?.Hide();
        if (dataResetModal == null) return;
        if (dataResetStatus != null)
        {
            dataResetStatus.text = "";
            dataResetStatus.color = muted;
        }
        RefreshDataResetModal();
        SyncLayerOrder();
        OpenCard(dataResetModal);
    }

    public void RefreshDataResetModal()
    {
        if (dataResetModal == null) return;
        for (int i = 0; i < ResetCategoryTitles.Length; i++)
        {
            int count = ModelLibrary.CountSavedData((ResetDataCategory)i);
            if (dataResetCountLabels[i] != null)
            {
                dataResetCountLabels[i].text = count > 0 ? $"{count}개 저장됨" : "비어 있음";
                dataResetCountLabels[i].color = count > 0 ? new Color(.76f, .88f, 1f) : muted;
            }
            if (dataResetButtons[i] != null)
                dataResetButtons[i].interactable = count > 0;
        }
        if (dataResetModal.gameObject.activeInHierarchy)
            RebuildLayout(dataResetModal);
    }

    public void ConfirmResetCategory(ResetDataCategory category, Action<string> onCleared = null)
    {
        Confirm(
            ResetConfirmPrompt(category),
            "초기화",
            "취소",
            () =>
            {
                app.ClearSavedDataCategory(category, out string msg);
                onCleared?.Invoke(msg);
            });
    }

    public bool IsLeaderboardOpen => leaderboardOpen && leaderboardWindow != null && leaderboardWindow.gameObject.activeSelf;
    public CharacterKind LeaderboardTabCharacter => leaderboardTabChar;

    public void SelectLeaderboardTab(CharacterKind character)
    {
        leaderboardTabChar = character;
        if (leaderboardCharTabs != null) Paint(leaderboardCharTabs, (int)character);
        if (leaderboardWindow != null && leaderboardWindow.gameObject.activeSelf)
            RefreshLeaderboardWindow();
    }

    public void ToggleLeaderboardWindow() => SetLeaderboardOpen(!leaderboardOpen);

    public void SetLeaderboardOpen(bool open)
    {
        leaderboardOpen = open;
        if (leaderboardWindow == null) return;
        if (open)
        {
            tooltip?.Hide();
            if (app != null) leaderboardTabChar = app.CurrentCharacter;
        }
        leaderboardWindow.gameObject.SetActive(open);
        if (open)
            RefreshLeaderboardWindow();
        if (trophyButton != null)
            UiKit.StyleButton(trophyButton, false, customBase: open ? new Color(.22f, .27f, .36f, 1f) : UiKit.HudGlass);
        UpdateLeaderboardWindowSize();
        PositionCameraControls();
        SyncLayerOrder();
        if (open)
        {
            RebuildLayout(leaderboardWindow);
            RebuildLayout(leaderboardListContent);
        }
    }

    float LeaderboardWindowWidth => layoutSize.x > 0f ? Mathf.Min(384f, layoutSize.x - 28f) : 384f;

    void UpdateLeaderboardWindowSize()
    {
        if (leaderboardWindow == null || layoutSize.y <= 0f) return;
        float maxH = Mathf.Clamp(layoutSize.y - 76f, 200f, 476f);
        leaderboardWindow.sizeDelta = new Vector2(LeaderboardWindowWidth, maxH);
    }

    void PositionTopRightButtons()
    {
        if (fullscreenButton == null) return;
        bool trophyVisible = trophyButton != null && trophyButton.gameObject.activeSelf;
        var fsRt = (RectTransform)fullscreenButton.transform;
        fsRt.anchoredPosition = new Vector2(trophyVisible ? -62f : -14f, -12f);
    }

    public void RefreshFullscreenButtonVisual()
    {
        if (fullscreenButton == null || fullscreenIconImg == null) return;
        bool isFull = app != null && app.IsFullscreen;
        fullscreenIconImg.sprite = isFull ? UiKit.FullscreenExitSprite : UiKit.FullscreenEnterSprite;
        fullscreenIconImg.color = isFull ? new Color(.75f, .88f, 1f, 1f) : ink;
        if (fullscreenTooltipTrigger != null)
        {
            if (isFull)
                fullscreenTooltipTrigger.SetContent("창 모드로 복원 (F11 / Alt+Enter)",
                    "직전 창 크기로 돌아가며 테두리 드래그와 최대화 버튼으로 자유롭게 조절할 수 있습니다.");
            else
                fullscreenTooltipTrigger.SetContent("전체화면 전환 (F11 / Alt+Enter)",
                    "모니터 네이티브 해상도에 맞춰 전체화면으로 전환합니다.");
        }
    }

    bool IsOverLeaderboardUi(Vector2 screen)
    {
        if (fullscreenButton != null && fullscreenButton.gameObject.activeInHierarchy &&
            RectTransformUtility.RectangleContainsScreenPoint((RectTransform)fullscreenButton.transform, screen))
            return true;
        if (trophyButton != null && trophyButton.gameObject.activeInHierarchy &&
            RectTransformUtility.RectangleContainsScreenPoint((RectTransform)trophyButton.transform, screen))
            return true;
        if (leaderboardWindow != null && leaderboardWindow.gameObject.activeInHierarchy &&
            RectTransformUtility.RectangleContainsScreenPoint(leaderboardWindow, screen))
            return true;
        return false;
    }

    public void RefreshLeaderboardWindow(CharacterKind? switchToChar = null)
    {
        if (switchToChar.HasValue) leaderboardTabChar = switchToChar.Value;
        if (leaderboardCharTabs != null) Paint(leaderboardCharTabs, (int)leaderboardTabChar);
        if (leaderboardListContent == null) return;
        for (int i = leaderboardListContent.childCount - 1; i >= 0; i--)
        {
            var child = leaderboardListContent.GetChild(i).gameObject;
            child.SetActive(false);
            child.transform.SetParent(null, false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(child);
            else UnityEngine.Object.DestroyImmediate(child);
        }

        var entries = ModelLibrary.ListLeaderboard(leaderboardTabChar);
        string tabCharName = leaderboardTabChar == CharacterKind.Human ? "사람" : "테크뇽";
        if (leaderboardResetBtn != null)
        {
            Caption(leaderboardResetBtn, $"{tabCharName} 기록 초기화");
            leaderboardResetBtn.interactable = entries.Count > 0;
        }
        if (entries.Count == 0)
        {
            Label(leaderboardListContent,
                $"아직 등록된 {tabCharName} 완주 기록이 없습니다.\n{tabCharName} 캐릭터로 최종 장애물 달리기 완주 후 '리더보드에 저장'을 눌러 등록해 보세요.",
                12, 0, muted, TextAnchor.MiddleCenter, lineSpacing: 1.35f);
        }
        else
        {
            for (int i = 0; i < entries.Count; i++)
            {
                int rank = i + 1;
                var entry = entries[i];
                var card = RoundedBox(leaderboardListContent, $"LbCard_{rank}", UiKit.CardBg);
                UiKit.AddBorder(card, rank == 1 ? new Color(.88f, .70f, .28f, .55f) : UiKit.CardBorder);
                card.gameObject.AddComponent<RectMask2D>();
                Vertical(card, 5, 10);

                // 1행: 순위 + 기록 이름(긴 이름 자동 줄바꿈 확장) + 완주 시간
                var topRow = Rect(card, "TopRow");
                var topHlg = topRow.gameObject.AddComponent<HorizontalLayoutGroup>();
                topHlg.spacing = 6;
                topHlg.childControlWidth = topHlg.childControlHeight = true;
                topHlg.childForceExpandWidth = topHlg.childForceExpandHeight = false;
                topHlg.childAlignment = TextAnchor.UpperLeft;
                var topLe = topRow.gameObject.AddComponent<LayoutElement>();
                topLe.minHeight = 20f;
                topLe.flexibleHeight = 0f;

                Color rankCol = rank == 1 ? new Color(.98f, .82f, .36f)
                    : rank == 2 ? new Color(.80f, .84f, .90f)
                    : rank == 3 ? new Color(.85f, .60f, .40f)
                    : muted;
                UiKit.CreateCrispText(topRow, font, $"#{rank}", 13, 20f, rankCol, TextAnchor.UpperLeft,
                    bold: true, fillParent: false, flexibleWidth: 0f, autoWidth: true);
                UiKit.CreateCrispText(topRow, font, entry.recordName, 13, 0f, ink, TextAnchor.UpperLeft,
                    bold: true, fillParent: false, flexibleWidth: 1f, lineSpacing: 1.2f);
                UiKit.CreateCrispText(topRow, font, $"{entry.timeSeconds:F2}초", 13, 20f,
                    new Color(.56f, .90f, .73f), TextAnchor.UpperRight,
                    bold: true, fillParent: false, flexibleWidth: 0f, autoWidth: true);

                // 2행: 캐릭터 · 코스 · 거리 · 충돌 · 점프
                string charTxt = entry.character == CharacterKind.Human ? "사람" : "테크뇽";
                Label(card,
                    $"{charTxt} · {entry.courseName} · 거리 {entry.distance:F2} · 충돌 {entry.collisions}회 · 점프 {entry.jumpSummary}",
                    11, 0, muted, TextAnchor.UpperLeft, lineSpacing: 1.22f);

                // 3행: 걷기/점프/길찾기 조합
                Label(card,
                    $"걷기: {entry.walkLabel}  /  점프: {entry.jumpLabel}\n길찾기: {entry.navLabel}",
                    11, 0, UiKit.Subtle, TextAnchor.UpperLeft, lineSpacing: 1.22f);

                // 4행: 불러오기 · 따로 저장 · 삭제 버튼
                var capturedEntry = entry;
                var actRow = Rect(card, "ActRow");
                var actHlg = actRow.gameObject.AddComponent<HorizontalLayoutGroup>();
                actHlg.spacing = 5;
                actHlg.childControlWidth = actHlg.childControlHeight = true;
                actHlg.childForceExpandWidth = false;
                actHlg.childForceExpandHeight = true;
                var actLe = actRow.gameObject.AddComponent<LayoutElement>();
                actLe.minHeight = actLe.preferredHeight = 28f;
                actLe.flexibleHeight = 0f;

                var loadBtn = MakeButton(actRow, "불러오기", () =>
                {
                    Confirm(
                        $"'{capturedEntry.recordName}' 기록을 불러오시겠습니까?\n불러오면 현재 설정된 값들이 저장된 값으로 변경됩니다.",
                        "불러오기",
                        "취소",
                        () =>
                        {
                            string feedback = app.LoadModelsFromLeaderboard(capturedEntry);
                            leaderboardStatusText.text = feedback;
                            leaderboardStatusText.color = new Color(.78f, .88f, 1f);
                            RebuildLayout(leaderboardWindow);
                        });
                }, false, 28, fontSizeOverride: 12);
                UiKit.StyleButton(loadBtn, false, customBase: new Color(.19f, .28f, .42f, 1f));
                var loadLe = loadBtn.GetComponent<LayoutElement>();
                loadLe.minWidth = 74f;
                loadLe.flexibleWidth = 1f;
                loadBtn.gameObject.AddComponent<TooltipTrigger>().Bind(tooltip,
                    "리더보드 기록 불러오기",
                    "이 기록에 사용된 걷기·점프·길찾기 모델과 코스 맵을 현재 화면에 불러옵니다.",
                    badgeImage: null);

                var exportBtn = MakeButton(actRow, "따로 저장", () =>
                {
                    PromptExportLeaderboardEntry(capturedEntry);
                }, false, 28, fontSizeOverride: 12);
                UiKit.StyleButton(exportBtn, false, customBase: new Color(.17f, .34f, .28f, 1f));
                var exportLe = exportBtn.GetComponent<LayoutElement>();
                exportLe.minWidth = exportLe.preferredWidth = 82f;
                exportLe.flexibleWidth = 0f;
                exportBtn.gameObject.AddComponent<TooltipTrigger>().Bind(tooltip,
                    "내 저장소에 따로 저장",
                    "이 기록의 모델·설정·코스 맵을 일반 로컬 저장소에 독립 복사합니다. 이후 리더보드에서 밀려나거나 초기화해도 유지됩니다.",
                    badgeImage: null);

                var delBtn = MakeButton(actRow, "삭제", () =>
                {
                    ModelLibrary.DeleteLeaderboardEntry(capturedEntry.id);
                    leaderboardStatusText.text = $"'{capturedEntry.recordName}' 기록을 삭제했습니다.";
                    leaderboardStatusText.color = muted;
                    RefreshLeaderboardWindow();
                    RefreshSelectedModelLabels();
                    RefreshDataResetModal();
                }, false, 28, fontSizeOverride: 12);
                UiKit.StyleButton(delBtn, false, customBase: new Color(.36f, .16f, .18f, 1f));
                var delLe = delBtn.GetComponent<LayoutElement>();
                delLe.minWidth = delLe.preferredWidth = 50f;
                delLe.flexibleWidth = 0f;
                delBtn.gameObject.AddComponent<TooltipTrigger>().Bind(tooltip,
                    "리더보드 기록 삭제",
                    "이 기록을 리더보드에서 삭제합니다. 따로 저장해 둔 일반 저장소 항목은 삭제되지 않습니다.",
                    badgeImage: null);
            }
        }

        RebuildLayout(leaderboardListContent);
        RebuildLayout(leaderboardWindow);
        var sr = leaderboardListContent.GetComponentInParent<ScrollRect>();
        if (sr != null)
        {
            sr.StopMovement();
            sr.content.anchoredPosition = Vector2.zero;
        }
    }
}
