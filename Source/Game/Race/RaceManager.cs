using System.Collections.Generic;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 一局比赛：倒计时 -> 计时 -> 按顺序过检查点 -> 终点 -> 名次 -> 结算。
///
/// 场景里这样摆：
///   1. 新建一个空 Actor 叫 "Checkpoints"，下面按顺序放空 Actor 当检查点 (放在路中间、贴着路面)。
///      最后一个子物体就是终点；如果场景里有叫 "Goal" 的 Actor (AI 用的终点)，就用它当终点。
///   2. 把这个脚本挂到场景里任意一个 Actor 上 (比如场景根节点)。
///   3. UI 可选：在 UICanvas 下放 Label，起名 RaceCountdown / RaceTimer / RacePosition，
///      结算面板 RaceResult (里面放 Label RaceResultText、按钮 RaceRetry / RaceMenu)。
///      名字对上就自动找到，不用拖；拖了以拖的为准。
///
/// 终点挂了 <see cref="FinishLine"/> 的话：玩家到终点会把全局变量 StageResult.Finished 设成 true，
/// 由 <see cref="ResultPage"/> 显示结算、处理按键，上面的 RaceResult 面板就不用了。
///
/// 按键：R = 回到上一个检查点；结束后 Enter = 再来一局，Esc = 回菜单。
/// 掉出赛道 (比上一个检查点低 FallDepth) 自动复位。
/// </summary>
public class RaceManager : Script
{
    // ---------------- 赛道 ----------------

    [EditorDisplay("赛道"), Tooltip("检查点的父物体，按子物体顺序过。留空 = 找叫 Checkpoints 的 Actor")]
    public Actor Checkpoints;

    [EditorDisplay("赛道"), Tooltip("终点。留空 = 找叫 Goal 的 Actor；也没有就用最后一个检查点")]
    public Actor Finish;

    [EditorDisplay("赛道"), Tooltip("离检查点多近 (cm) 算通过。按路宽调，20 米 = 2000")]
    public float CheckpointRadius = 2000.0f;

    [EditorDisplay("赛道"), Tooltip("比上一个检查点低这么多 (cm) 就算掉下去了，自动复位")]
    public float FallDepth = 3000.0f;

    [EditorDisplay("赛道"), Tooltip("最好成绩存档用的名字。留空 = 用场景名")]
    public string TrackId = "";

    // ---------------- 流程 ----------------

    [EditorDisplay("流程"), Tooltip("倒计时几秒")]
    public int CountdownSeconds = 3;

    [EditorDisplay("流程"), Tooltip("结算后 回菜单 去的场景")]
    public SceneReference MenuScene;

    [EditorDisplay("流程")]
    public KeyboardKeys RespawnKey = KeyboardKeys.R;

    [EditorDisplay("流程")]
    public KeyboardKeys RetryKey = KeyboardKeys.Return;

    [EditorDisplay("流程")]
    public KeyboardKeys MenuKey = KeyboardKeys.Escape;

    // ---------------- UI (可选，留空按名字找) ----------------

    [EditorDisplay("UI"), Tooltip("留空 = 找叫 RaceCountdown 的 UIControl")]
    public UIControl CountdownLabel;

    [EditorDisplay("UI"), Tooltip("留空 = 找叫 RaceTimer 的 UIControl")]
    public UIControl TimerLabel;

    [EditorDisplay("UI"), Tooltip("留空 = 找叫 RacePosition 的 UIControl")]
    public UIControl PositionLabel;

    [EditorDisplay("UI"), Tooltip("结算面板，开局隐藏。留空 = 找叫 RaceResult 的 UIControl")]
    public UIControl ResultPanel;

    [EditorDisplay("UI"), Tooltip("留空 = 找叫 RaceResultText 的 UIControl")]
    public UIControl ResultLabel;

    [EditorDisplay("UI"), Tooltip("留空 = 找叫 RaceRetry 的 UIControl")]
    public UIControl RetryButton;

    [EditorDisplay("UI"), Tooltip("留空 = 找叫 RaceMenu 的 UIControl")]
    public UIControl MenuButton;

    [EditorDisplay("调试"), Tooltip("编辑器里画出检查点范围和顺序")]
    public bool DrawCheckpoints = true;

    // ---------------- 状态 ----------------

    public enum RaceState
    {
        Countdown,
        Racing,
        Finished,
    }

    private class Entry
    {
        public Racer Racer;
        public WheeledVehicle Vehicle;
        public bool IsPlayer;
        public int Next;            // 下一个要过的检查点 (== 点数 表示已到终点)
        public bool Finished;
        public float FinishTime;
        public int FinishOrder;
        public Transform Respawn;   // 上一个检查点 (开局 = 起点)
        public float RespawnCooldown;
        public Vector3 LastPosition; // 上一帧的位置 (车太快时一帧会跨过检查点)
        public int Rival;           // 第几个对手 (1 开始)，用来取名字
    }

    public RaceState State { get; private set; } = RaceState.Countdown;

    /// <summary>比赛用时 (秒)。倒计时时为 0</summary>
    public float RaceTime { get; private set; }

    /// <summary>玩家名次 (1 开始)</summary>
    public int PlayerPosition { get; private set; } = 1;

    public int RacerCount => _entries.Count;

    private readonly List<Actor> _points = new List<Actor>();
    private readonly List<Entry> _entries = new List<Entry>();
    private Entry _player;
    private FinishLine _line;
    private float _countdown;
    private int _finishCount;
    private int _bestMs = -1;
    private bool _newBest;
    private float _goHideTimer;
    private Button _retry, _menu;
    private string _shownTimer, _shownPosition, _shownCountdown;

    // =====================================================================
    // 生命周期
    // =====================================================================

    public override void OnStart()
    {
        _line = Level.FindScript<FinishLine>();
        if (_line != null)
            Finish = _line.Actor;
        CollectCheckpoints();
        CollectRacers();
        FindUI();
        // 玩家车由 CarSelector 生成，它可能比这里晚：生成时再加进来
        CarSelector.PlayerCarSpawned += OnPlayerCarSpawned;

        // 场景在 Flax 里都叫 "Scene"，用场景名会让两个赛段共用一个最佳成绩，所以优先用赛段编号
        if (string.IsNullOrEmpty(TrackId) && _line != null)
            TrackId = "ss" + _line.Stage;
        if (string.IsNullOrEmpty(TrackId))
            TrackId = Actor.Scene != null ? Actor.Scene.Name : "track";
        SaveGame.LoadValue(BestKey, ref _bestMs);
        if (_bestMs <= 0)
            _bestMs = -1;

        _retry = Hook(RetryButton, Retry);
        _menu = Hook(MenuButton, BackToMenu);
        if (ResultPanel != null)
            ResultPanel.IsActive = false;

        if (_points.Count == 0)
            Debug.LogWarning("RaceManager: 没有检查点 (没找到 Checkpoints 或 Goal)，只计时，不会结束");
        if (_player == null && Level.FindScript<CarSelector>() == null)
            Debug.LogWarning("RaceManager: 场景里没有玩家车 (Drive)，也没有 CarSelector");

        // 倒计时：所有车锁住
        State = RaceState.Countdown;
        _countdown = Mathf.Max(CountdownSeconds, 0);
        foreach (var e in _entries)
            Freeze(e, true);
        if (_countdown <= 0)
            StartRace();
    }

    public override void OnDisable()
    {
        CarSelector.PlayerCarSpawned -= OnPlayerCarSpawned;
        if (_retry != null) _retry.Clicked -= Retry;
        if (_menu != null) _menu.Clicked -= BackToMenu;
        _retry = _menu = null;
    }

    public override void OnUpdate()
    {
        float dt = Time.DeltaTime;

        switch (State)
        {
        case RaceState.Countdown:
            _countdown -= dt;
            if (_countdown <= 0.0f)
                StartRace();
            break;

        case RaceState.Racing:
            RaceTime += dt;
            foreach (var e in _entries)
                UpdateEntry(e, dt);
            UpdatePositions();
            if (Input.GetKeyDown(RespawnKey) && _player != null && !_player.Finished)
                RespawnEntry(_player);
            break;

        case RaceState.Finished:
            // 结束后 AI 还在跑，继续算它们的成绩
            RaceTime += dt;
            foreach (var e in _entries)
                if (!e.IsPlayer)
                    UpdateEntry(e, dt);
            if (_line != null)
                break; // 按键由 ResultPage 处理
            if (Input.GetKeyDown(RetryKey))
                Retry();
            else if (Input.GetKeyDown(MenuKey))
                BackToMenu();
            break;
        }

        if (_goHideTimer > 0.0f)
            _goHideTimer -= dt;

        UpdateHud();
    }

    // =====================================================================
    // 准备
    // =====================================================================

    private void CollectCheckpoints()
    {
        _points.Clear();
        if (Checkpoints == null)
            Checkpoints = Level.FindActor("Checkpoints");
        if (Checkpoints != null)
        {
            foreach (var child in Checkpoints.Children)
                _points.Add(child);
        }

        if (Finish == null)
            Finish = Level.FindActor("Goal");
        // 终点一定排在最后
        if (Finish != null)
        {
            _points.Remove(Finish);
            _points.Add(Finish);
        }
    }

    private void CollectRacers()
    {
        _entries.Clear();
        _player = null;
        int rivals = 0;
        foreach (var racer in Level.GetScripts<Racer>())
        {
            if (racer.Actor is not WheeledVehicle vehicle || !racer.Enabled)
                continue;
            var e = new Entry
            {
                Racer = racer,
                Vehicle = vehicle,
                IsPlayer = racer is Drive,
                Respawn = vehicle.Transform,
                LastPosition = vehicle.Position,
            };
            if (!e.IsPlayer)
                e.Rival = ++rivals;
            _entries.Add(e);
            if (e.IsPlayer && _player == null)
                _player = e;
        }
    }

    // CarSelector 生成了玩家车 (开局，或者换车)：换掉列表里的玩家车。
    // 不能整个重新 CollectRacers：倒计时里别的车的脚本是关着的，会被漏掉
    private void OnPlayerCarSpawned(Actor car)
    {
        _entries.RemoveAll(e => e.IsPlayer);
        _player = null;
        var racer = car.GetScript<Racer>();
        if (racer == null || car is not WheeledVehicle vehicle)
            return;
        var entry = new Entry
        {
            Racer = racer,
            Vehicle = vehicle,
            IsPlayer = racer is Drive,
            Respawn = vehicle.Transform,
            LastPosition = vehicle.Position,
        };
        _entries.Add(entry);
        if (entry.IsPlayer)
            _player = entry;
        if (State == RaceState.Countdown)
            Freeze(entry, true);
    }

    private void FindUI()
    {
        CountdownLabel ??= FindControl("RaceCountdown");
        TimerLabel ??= FindControl("RaceTimer");
        PositionLabel ??= FindControl("RacePosition");
        ResultPanel ??= FindControl("RaceResult");
        ResultLabel ??= FindControl("RaceResultText");
        RetryButton ??= FindControl("RaceRetry");
        MenuButton ??= FindControl("RaceMenu");
    }

    private static UIControl FindControl(string name) => Level.FindActor(name) as UIControl;

    private static Button Hook(UIControl control, System.Action onClick)
    {
        if (control?.Control is not Button button)
            return null;
        button.Clicked += onClick;
        return button;
    }

    // =====================================================================
    // 比赛
    // =====================================================================

    private void StartRace()
    {
        State = RaceState.Racing;
        RaceTime = 0.0f;
        _goHideTimer = 1.0f;
        foreach (var e in _entries)
            Freeze(e, false);
    }

    // 锁车 = 关掉驾驶脚本 (Drive / Enemy) + 拉手刹
    private static void Freeze(Entry e, bool freeze)
    {
        e.Racer.Enabled = !freeze;
        if (freeze)
        {
            e.Vehicle.ClearInput();
            e.Vehicle.SetHandbrake(1.0f);
            e.Vehicle.SetBrake(1.0f);
        }
        else
        {
            e.Vehicle.SetHandbrake(0.0f);
            e.Vehicle.SetBrake(0.0f);
        }
    }

    private void UpdateEntry(Entry e, float dt)
    {
        if (e.Finished)
            return;

        if (e.RespawnCooldown > 0.0f)
            e.RespawnCooldown -= dt;

        if (_points.Count == 0)
            return;

        // 过检查点：只认下一个，跳过不算 (防抄近路)
        var point = _points[e.Next];
        float radius = _line != null && point == Finish ? _line.Radius : CheckpointRadius;
        var from = e.LastPosition;
        e.LastPosition = e.Vehicle.Position;
        if (DistanceToPath(point.Position, from, e.Vehicle.Position) <= radius)
        {
            e.Next++;
            if (e.Next >= _points.Count)
            {
                FinishEntry(e);
                return;
            }
            e.Respawn = MakeRespawn(point, _points[e.Next]);
        }

        // 掉下去了
        if (e.RespawnCooldown <= 0.0f && e.Vehicle.Position.Y < e.Respawn.Translation.Y - FallDepth)
            RespawnEntry(e);
    }

    // 点到 "这一帧走过的线段" 的距离。只看当前位置的话，超音速时可能一帧就跨过去了
    private static float DistanceToPath(Vector3 point, Vector3 from, Vector3 to)
    {
        var path = to - from;
        float lengthSq = (float)path.LengthSquared;
        float t = lengthSq > 0.001f ? Mathf.Saturate((float)Vector3.Dot(point - from, path) / lengthSq) : 1.0f;
        return (float)Vector3.Distance(point, from + path * t);
    }

    // 复位点：检查点位置抬高 1 米，车头朝向下一个检查点
    private static Transform MakeRespawn(Actor point, Actor next)
    {
        Vector3 dir = next.Position - point.Position;
        dir.Y = 0;
        var rotation = dir.LengthSquared > 1.0f ? Quaternion.LookRotation((Float3)dir.Normalized, Float3.Up) : point.Orientation;
        return new Transform(point.Position + Vector3.Up * 100.0f, rotation);
    }

    private static void RespawnEntry(Entry e)
    {
        if (e.RespawnCooldown > 0.0f)
            return;
        e.RespawnCooldown = 1.0f;
        e.Vehicle.LinearVelocity = Vector3.Zero;
        e.Vehicle.AngularVelocity = Vector3.Zero;
        e.Vehicle.Position = e.Respawn.Translation;
        e.Vehicle.Orientation = e.Respawn.Orientation;
        e.LastPosition = e.Respawn.Translation;
    }

    private void FinishEntry(Entry e)
    {
        e.Finished = true;
        e.FinishTime = RaceTime;
        e.FinishOrder = ++_finishCount;

        if (!e.IsPlayer)
            return;

        // 玩家到终点：车自己滑停，弹结算
        PlayerPosition = e.FinishOrder;
        e.Racer.Enabled = false;
        e.Vehicle.SetBrake(0.5f);

        int ms = Mathf.RoundToInt(e.FinishTime * 1000.0f);
        _newBest = _bestMs < 0 || ms < _bestMs;
        if (_newBest)
        {
            _bestMs = ms;
            SaveGame.SaveValue(BestKey, ms);
        }

        State = RaceState.Finished;
        if (_line != null)
            StageResult.Finish(_line.Stage, ms, e.FinishOrder, _bestMs, _newBest);
        else
            ShowResult(e);
    }

    /// <summary>这辆车的车手名字。</summary>
    public string DriverName(Racer racer)
    {
        var entry = _entries.Find(e => e.Racer == racer);
        if (entry == null)
            return racer.Actor.Name;
        return entry.IsPlayer ? PlayerProfile.Name : Tr.Get("rival." + entry.Rival + ".driver", "AI " + entry.Rival);
    }

    /// <summary>排行榜 (按名次排好)：到终点的在前，没到的按现在跑到哪排。</summary>
    public List<StageRow> GetRows()
    {
        var sorted = new List<Entry>(_entries);
        sorted.Sort((a, b) =>
        {
            if (a == b)
                return 0;
            if (a.Finished && b.Finished)
                return a.FinishOrder.CompareTo(b.FinishOrder);
            if (a.Finished != b.Finished)
                return a.Finished ? -1 : 1;
            return IsAhead(a, b) ? -1 : IsAhead(b, a) ? 1 : 0;
        });

        var rows = new List<StageRow>();
        foreach (var e in sorted)
        {
            string driver, car;
            if (e.IsPlayer)
            {
                driver = DriverName(e.Racer);
                int index = CarChoice.IndexOf(e.Vehicle);
                car = index >= 0 ? CarChoice.Name(index) : e.Vehicle.Name;
            }
            else
            {
                // 对手的名字在翻译表里：rival.1.driver、rival.1.car…
                driver = DriverName(e.Racer);
                car = Tr.Get("rival." + e.Rival + ".car", e.Vehicle.Name);
            }
            rows.Add(new StageRow { Driver = driver, Car = car, IsPlayer = e.IsPlayer, Finished = e.Finished, Time = e.FinishTime });
        }
        return rows;
    }

    private string BestKey => "best_time_" + TrackId;

    // 名次：先比到终点的先后，没到终点的比 过了几个检查点，再比 离下一个检查点多远
    private void UpdatePositions()
    {
        if (_player == null)
            return;
        if (_player.Finished)
        {
            PlayerPosition = _player.FinishOrder;
            return;
        }

        int ahead = 0;
        foreach (var e in _entries)
        {
            if (e == _player)
                continue;
            if (e.Finished || IsAhead(e, _player))
                ahead++;
        }
        PlayerPosition = ahead + 1;
    }

    private bool IsAhead(Entry a, Entry b)
    {
        if (a.Next != b.Next)
            return a.Next > b.Next;
        if (_points.Count == 0 || a.Next >= _points.Count)
            return false;
        var target = _points[a.Next].Position;
        return Vector3.Distance(a.Vehicle.Position, target) < Vector3.Distance(b.Vehicle.Position, target);
    }

    // =====================================================================
    // 结算
    // =====================================================================

    public void Retry()
    {
        var scene = Actor.Scene;
        if (scene != null)
            Level.ChangeSceneAsync(scene.ID);
    }

    public void BackToMenu()
    {
        if (MenuScene.ID != System.Guid.Empty)
            Level.ChangeSceneAsync(MenuScene);
        else
            Debug.LogWarning("RaceManager: 没有设置 MenuScene");
    }

    private void ShowResult(Entry e)
    {
        string text = Tr.Format("race.result.time", "Time: {0}", FormatTime(e.FinishTime)) + "\n"
                      + Tr.Format("race.result.position", "Position: {0} / {1}", e.FinishOrder, _entries.Count) + "\n"
                      + (_newBest
                          ? Tr.Get("race.result.newbest", "New best time!")
                          : Tr.Format("race.result.best", "Best: {0}", FormatTime(_bestMs / 1000.0f))) + "\n\n"
                      + Tr.Get("race.result.keys", "Enter: retry    Esc: menu");

        if (ResultPanel != null)
            ResultPanel.IsActive = true;
        if (ResultLabel?.Control is Label label)
            label.Text = text;
        else
            Debug.Log("RaceManager 结算:\n" + text);
    }

    // =====================================================================
    // HUD
    // =====================================================================

    private void UpdateHud()
    {
        // 倒计时 3 2 1 GO
        string countdown = "";
        if (State == RaceState.Countdown)
            countdown = Mathf.CeilToInt(_countdown).ToString();
        else if (_goHideTimer > 0.0f)
            countdown = Tr.Get("race.go", "GO!");
        SetLabel(CountdownLabel, countdown, ref _shownCountdown, true);

        // 计时 + 检查点
        string timer = FormatTime(State == RaceState.Finished && _player != null ? _player.FinishTime : RaceTime);
        if (_player != null && _points.Count > 0)
            timer += "   " + Tr.Format("race.checkpoint", "CP {0}/{1}", Mathf.Min(_player.Next, _points.Count), _points.Count);
        SetLabel(TimerLabel, timer, ref _shownTimer, false);

        // 名次 (只有自己一辆车时不显示)
        string position = _entries.Count > 1 ? Tr.Format("race.position", "{0} / {1}", PlayerPosition, _entries.Count) : "";
        SetLabel(PositionLabel, position, ref _shownPosition, true);
    }

    private static void SetLabel(UIControl control, string text, ref string shown, bool hideWhenEmpty)
    {
        if (control == null || text == shown)
            return;
        shown = text;
        if (hideWhenEmpty)
            control.IsActive = !string.IsNullOrEmpty(text);
        if (control.Control is Label label)
            label.Text = text;
    }

    /// <summary>秒 -> 分:秒.毫秒，比如 3:05.120</summary>
    public static string FormatTime(float seconds)
    {
        if (seconds < 0)
            seconds = 0;
        int ms = Mathf.RoundToInt(seconds * 1000.0f);
        return $"{ms / 60000}:{ms / 1000 % 60:00}.{ms % 1000:000}";
    }

    // =====================================================================
    // 编辑器里画检查点
    // =====================================================================

#if FLAX_EDITOR
    public override void OnDebugDraw()
    {
        if (!DrawCheckpoints)
            return;

        // 编辑时 OnStart 没跑过，现找
        var points = new List<Actor>();
        var parent = Checkpoints ?? Level.FindActor("Checkpoints");
        if (parent != null)
            points.AddRange(parent.Children);
        var finish = Finish ?? Level.FindActor("Goal");
        if (finish != null && !points.Contains(finish))
            points.Add(finish);

        for (int i = 0; i < points.Count; i++)
        {
            bool last = i == points.Count - 1;
            var color = last ? Color.Red : Color.Yellow;
            var position = points[i].Position;
            DebugDraw.DrawWireSphere(new BoundingSphere(position, CheckpointRadius), color, 0, true);
            DebugDraw.DrawText(last ? "FINISH" : (i + 1).ToString(), position + Vector3.Up * 300.0f, color, 24, 0.0f, 1.0f);
            if (i > 0)
                DebugDraw.DrawLine(points[i - 1].Position, position, Color.Orange, 0, true);
        }
    }
#endif
}
