using System.Threading.Tasks;
using FlaxEngine;

namespace Game;

/// <summary>
/// 挂在玩家的车上 (和 Drive / CarController 同一个 Actor)。
/// 比赛中记下发生了什么 (最高速度、撞车、漂移、完美驾驶层数…)，
/// 按 F9 (或者调用 <see cref="GenerateStory"/>) 让小模型写一段剧情，写好后暂停比赛放出来。
/// 以后有了终点，在比赛结束时调用 GenerateStory 就行。
/// 只在机娘模式显示 (纯净赛车模式 / 没通过检测时不生成)。
/// </summary>
public class RaceStoryRecorder : Script
{
    [Tooltip("这台车的机娘设定 (Game.CharacterSheet 的 Json Asset)，例如 Content/Story/Characters/MapleQ")]
    public JsonAsset Character;

    [Tooltip("剧情页没有图时用的占位图")]
    public Texture Placeholder;

    [Tooltip("测试用：按这个键生成剧情")]
    public KeyboardKeys GenerateKey = KeyboardKeys.F9;

    [Tooltip("测试用：纯净赛车模式 / 没通过检测也生成")]
    public bool IgnoreMechaGirlGate = false;

    [Tooltip("开局就在后台加载模型，之后生成快很多 (要多用 1~2 GB 内存)")]
    public bool PreloadModel = true;

    private Drive _drive;
    private RaceSummary _race;
    private float _startMileage;
    private Vector3 _lastHitVelocity;
    private float _lastEnergy;

    private Task<StorySlide[]> _generating;
    private Actor _playerActor;
    private float _savedTimeScale = 1.0f;

    /// <summary>正在生成或者正在放剧情。</summary>
    public bool IsBusy => _generating != null || _playerActor != null;

    /// <inheritdoc/>
    public override void OnStart()
    {
        _drive = Actor.GetScript<Drive>();
        if (_drive == null)
            Debug.LogWarning("RaceStoryRecorder: 这个 Actor 上没有 Drive，记不了比赛", this);
        ResetRace();

        if (PreloadModel && CanShow())
            _ = LocalLlm.EnsureStartedAsync();
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        // 放剧情时被关掉：恢复时间
        if (_playerActor != null)
            CloseStory();
    }

    /// <summary>重新开始记录 (新的一场比赛)。</summary>
    public void ResetRace()
    {
        _race = new RaceSummary();
        _startMileage = _drive != null ? _drive.Mileage : 0.0f;
        _lastHitVelocity = _drive != null ? _drive.LastHitVelocity : Vector3.Zero;
        _lastEnergy = _drive != null ? _drive.Energy : 0.0f;
    }

    /// <inheritdoc/>
    public override void OnUpdate()
    {
        if (_generating != null)
        {
            if (_generating.IsCompleted)
            {
                var slides = _generating.Result; // GenerateAsync 不会抛异常
                _generating = null;
                ShowStory(slides);
            }
            return;
        }
        if (_playerActor != null)
            return;

        Record(Time.DeltaTime);

        if (Input.GetKeyDown(GenerateKey))
            GenerateStory();
    }

    private void Record(float dt)
    {
        if (_drive == null || dt <= 0.0f)
            return;

        _race.Seconds += dt;
        if (_drive.Actor is WheeledVehicle vehicle)
            _race.TopSpeedKmh = Mathf.Max(_race.TopSpeedKmh, WorldScale.ToSpeedometerKmh(Mathf.Abs(vehicle.ForwardSpeed)));
        _race.DistanceKm = (_drive.Mileage - _startMileage) / 100000.0f; // cm -> km

        if (_drive.IsDrifting)
            _race.DriftSeconds += dt;

        // 每次碰撞 LastHitVelocity 都会变
        var hit = _drive.LastHitVelocity;
        if (hit != _lastHitVelocity)
        {
            _lastHitVelocity = hit;
            _race.Crashes++;
            if (_drive.LastHitRacer != null)
                _race.CrashesWithRacers++;
        }

        // 灵能只有用技能时才会减少
        var energy = _drive.Energy;
        if (energy < _lastEnergy - 0.01f)
            _race.UsedSkill = true;
        _lastEnergy = energy;

        if (_drive is CarController maple)
        {
            _race.PerfectDriveLevel = Mathf.Max(_race.PerfectDriveLevel, CarController.GetLevel());
            _race.PerfectDriveMax = maple.MaxLevel;
        }
    }

    private bool CanShow() => IgnoreMechaGirlGate || MechaGirlContent.MechaGirlsVisible;

    /// <summary>用这场比赛的记录生成一段剧情，写好后自动放。</summary>
    public void GenerateStory()
    {
        if (IsBusy)
            return;
        if (!CanShow())
        {
            Debug.Log("RaceStoryRecorder: 现在不是机娘模式，不生成剧情 (测试可以勾 IgnoreMechaGirlGate)");
            return;
        }

        var character = Character ? Character.GetInstance<CharacterSheet>() : null;
        var race = _race;
        Debug.Log("RaceStoryRecorder: 正在写剧情...\n" + race.ToPromptZh());
        _generating = Task.Run(() => StoryGenerator.GenerateAsync(character, race));
    }

    private void ShowStory(StorySlide[] slides)
    {
        foreach (var slide in slides)
            Debug.Log($"[剧情] {slide.SpeakerZh}: {slide.TextZh}");

        // 暂停比赛 (StoryPlayer 用不受暂停影响的时间)
        _savedTimeScale = Time.TimeScale;
        Time.TimeScale = 0.0f;

        _playerActor = new EmptyActor { Name = "Generated Story" };
        var player = _playerActor.AddScript<StoryPlayer>();
        player.SlidesOverride = slides;
        player.Placeholder = Placeholder;
        player.AskName = false;
        player.OnlyOnce = false;
        player.Finished += () => Scripting.InvokeOnUpdate(CloseStory);
        Level.SpawnActor(_playerActor);
    }

    private void CloseStory()
    {
        Time.TimeScale = _savedTimeScale > 0.0f ? _savedTimeScale : 1.0f;
        if (_playerActor != null)
        {
            Destroy(_playerActor);
            _playerActor = null;
        }
        ResetRace();
    }
}
