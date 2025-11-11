using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;

class TurnclockMod : GameModification
{
    const string HarmonyId = "com.hexofsteel.turnclock";

    static readonly Lazy<MethodInfo> NextTurnConfirmationMethod = new Lazy<MethodInfo>(() => AccessTools.Method(typeof(TurnManager), "NextTurnConfirmation"));

    Harmony _harmony;
    GameObject _timerHost;
    TurnTimerBehaviour _timerBehaviour;
    TurnclockConfig _config;
    TextMeshProUGUI _timerLabel;
    bool _forceInProgress;

    public static TurnclockMod Instance { get; private set; }

    public float TurnLimitSeconds => _config?.TurnTimeSeconds ?? 0f;

    public TurnclockMod(Mod mod) : base(mod)
    {
        Instance = this;
    }

    public override void OnModInitialization(Mod mod)
    {
        Log("Initializing Turnclock mod...");
        _config = TurnclockConfig.Load(mod, message => Log(message));
        EnsureTimerBehaviour();

        _harmony = new Harmony(HarmonyId);
        _harmony.PatchAll();
    }

    public override void OnModUnloaded()
    {
        Log("Unloading Turnclock mod...");

        try
        {
            _timerBehaviour?.StopTimer();
            if (_timerHost != null)
            {
                UnityEngine.Object.Destroy(_timerHost);
                _timerHost = null;
            }
        }
        catch (Exception ex)
        {
            Log("Failed to dispose timer object: " + ex, LogType.Warning);
        }

        _harmony?.UnpatchAll(HarmonyId);
        _harmony = null;
        Instance = null;
    }

    internal void HandleTurnStart(Player player)
    {
        if (_timerBehaviour == null)
        {
            return;
        }

        if (player == null)
        {
            _timerBehaviour.StopTimer();
            return;
        }

        if (player.IsComputer)
        {
            _timerBehaviour.StopTimer();
            return;
        }

        if (Utils.IsRealtimeMultiplayer() && player.Nickname != PlayerSettings.Instance.Username)
        {
            _timerBehaviour.StopTimer();
            return;
        }

        if (GameData.Instance != null && GameData.Instance.endOfTurnPanelOpen)
        {
            _timerBehaviour.StopTimer();
            return;
        }

        if (TurnLimitSeconds <= 0f)
        {
            _timerBehaviour.StopTimer();
            return;
        }

        var label = EnsureTimerLabel();
        if (label != null)
        {
            _timerBehaviour.AttachLabel(label);
        }
        _timerBehaviour.StartTimer(TurnLimitSeconds);
    }

    internal void HandleTurnEnd()
    {
        _timerBehaviour?.StopTimer();
    }

    internal void TryForceEndTurn()
    {
        if (_forceInProgress)
        {
            return;
        }

        var turnManager = TurnManager.instance;
        if (turnManager == null)
        {
            return;
        }

        _forceInProgress = true;
        try
        {
            var method = NextTurnConfirmationMethod.Value;
            if (method != null)
            {
                method.Invoke(turnManager, null);
            }
            else
            {
                turnManager.ButtonNextTurn();
            }
        }
        catch (Exception ex)
        {
            Log("Failed to force end turn: " + ex, LogType.Error);
        }
        finally
        {
            _forceInProgress = false;
        }
    }

    void EnsureTimerBehaviour()
    {
        if (_timerHost != null)
        {
            return;
        }

        _timerHost = new GameObject("TurnclockTimerHost");
        UnityEngine.Object.DontDestroyOnLoad(_timerHost);
        _timerBehaviour = _timerHost.AddComponent<TurnTimerBehaviour>();
        _timerBehaviour.Initialize(this);
        HandleTurnStart(TurnManager.currPlayer);
        if (_timerLabel != null)
        {
            _timerBehaviour.AttachLabel(_timerLabel);
        }
    }

    TextMeshProUGUI EnsureTimerLabel()
    {
        if (_timerLabel != null)
        {
            return _timerLabel;
        }

        var uiManager = UIManager.instance;
        if (uiManager == null)
        {
            return null;
        }

        var vpLabel = uiManager.numberOfVP_Text;
        if (vpLabel == null)
        {
            return null;
        }
        Transform parentTransform = vpLabel.transform.parent;

        var existing = parentTransform.Find("TurnclockTimerLabel");
        if (existing != null)
        {
            _timerLabel = existing.GetComponent<TextMeshProUGUI>();
            if (_timerLabel != null)
            {
                _timerLabel.text = string.Empty;
                _timerLabel.gameObject.SetActive(false);
                _timerBehaviour?.AttachLabel(_timerLabel);
            }
            return _timerLabel;
        }

        var labelGO = new GameObject("TurnclockTimerLabel");
        labelGO.transform.SetParent(parentTransform, worldPositionStays: false);
        labelGO.transform.SetAsLastSibling();

        var rect = labelGO.AddComponent<RectTransform>();
        rect.anchorMin = vpLabel.rectTransform.anchorMin;
        rect.anchorMax = vpLabel.rectTransform.anchorMax;
        rect.pivot = vpLabel.rectTransform.pivot;
    rect.anchoredPosition = vpLabel.rectTransform.anchoredPosition + new Vector2(125f, 0f);
        rect.sizeDelta = new Vector2(180f, vpLabel.rectTransform.sizeDelta.y);

        _timerLabel = labelGO.AddComponent<TextMeshProUGUI>();
        _timerLabel.text = string.Empty;
        _timerLabel.fontSize = 20f;
        _timerLabel.enableWordWrapping = false;
        _timerLabel.alignment = TextAlignmentOptions.Center;
        _timerLabel.raycastTarget = false;
        _timerLabel.color = new Color32(255, 230, 128, 255);
        _timerLabel.gameObject.SetActive(false);

        _timerBehaviour?.AttachLabel(_timerLabel);

        return _timerLabel;
    }
    class TurnTimerBehaviour : MonoBehaviour
    {
        TurnclockMod _owner;
        float _remainingSeconds;
        bool _isRunning;
        TextMeshProUGUI _label;
        Color _labelBaseColor = Color.white;
        const float UrgentThresholdSeconds = 10f;

        public void Initialize(TurnclockMod owner)
        {
            _owner = owner;
        }

        public void AttachLabel(TextMeshProUGUI label)
        {
            _label = label;
            if (_label != null)
            {
                _labelBaseColor = _label.color;
                _label.text = string.Empty;
                _label.gameObject.SetActive(false);
                _label.color = _labelBaseColor;
            }
        }

        public void StartTimer(float seconds)
        {
            if (seconds <= 0f)
            {
                StopTimer();
                return;
            }

            _remainingSeconds = seconds;
            _isRunning = true;
            UpdateVisual();
        }

        public void StopTimer()
        {
            _isRunning = false;
            _remainingSeconds = 0f;
            if (_label != null)
            {
                _label.text = string.Empty;
                _label.gameObject.SetActive(false);
                _label.color = _labelBaseColor;
            }
        }

        void Update()
        {
            if (!_isRunning)
            {
                return;
            }

            _remainingSeconds -= Time.unscaledDeltaTime;
            if (_remainingSeconds <= 0f)
            {
                _isRunning = false;
                _remainingSeconds = 0f;
                UpdateVisual();
                _owner?.TryForceEndTurn();
            }
            else
            {
                UpdateVisual();
            }
        }

        void UpdateVisual()
        {
            if (_label == null)
            {
                return;
            }

            _label.gameObject.SetActive(true);
            _label.text = FormatTime(_remainingSeconds);
            _label.color = (_remainingSeconds <= UrgentThresholdSeconds) ? Color.red : _labelBaseColor;
        }

        static string FormatTime(float seconds)
        {
            var clampedSeconds = Mathf.Max(0, Mathf.CeilToInt(seconds));
            var minutes = clampedSeconds / 60;
            var secs = clampedSeconds % 60;
            return string.Format("{0:00}:{1:00}", minutes, secs);
        }
    }
}

class TurnclockConfig
{
    const float DefaultTurnTimeSeconds = 180f;
    const string ConfigFileName = "TurnclockConfig.json";

    [JsonProperty("turnTimeSeconds")]
    public float TurnTimeSeconds { get; set; } = DefaultTurnTimeSeconds;

    public static TurnclockConfig Load(Mod mod, Action<string> log)
    {
        var configPath = Path.Combine(mod.InstallLocation, ConfigFileName);
        try
        {
            if (File.Exists(configPath))
            {
                var json = File.ReadAllText(configPath);
                var config = JsonConvert.DeserializeObject<TurnclockConfig>(json) ?? new TurnclockConfig();
                config.TurnTimeSeconds = Mathf.Max(0f, config.TurnTimeSeconds);
                return config;
            }

            var defaultConfig = new TurnclockConfig();
            var serialized = JsonConvert.SerializeObject(defaultConfig, Formatting.Indented);
            File.WriteAllText(configPath, serialized);
            log?.Invoke("Created default TurnclockConfig.json (180s limit).");
            return defaultConfig;
        }
        catch (Exception ex)
        {
            log?.Invoke("Failed to load TurnclockConfig.json: " + ex);
            return new TurnclockConfig();
        }
    }
}

[HarmonyPatch(typeof(TurnManager), "SetNextPlayerPlaying")]
class TurnManager_SetNextPlayerPlaying_Patch
{
    static void Postfix()
    {
        TurnclockMod.Instance?.HandleTurnStart(TurnManager.currPlayer);
    }
}

[HarmonyPatch(typeof(TurnManager), "Start")]
class TurnManager_Start_Patch
{
    static void Postfix()
    {
        TurnclockMod.Instance?.HandleTurnStart(TurnManager.currPlayer);
    }
}

[HarmonyPatch(typeof(TurnManager), nameof(TurnManager.CloseEndTurnPanel))]
class TurnManager_CloseEndTurnPanel_Patch
{
    static void Postfix()
    {
        TurnclockMod.Instance?.HandleTurnStart(TurnManager.currPlayer);
    }
}

[HarmonyPatch(typeof(TurnManager), nameof(TurnManager.NextTurn))]
class TurnManager_NextTurn_Patch
{
    static void Prefix()
    {
        TurnclockMod.Instance?.HandleTurnEnd();
    }
}
