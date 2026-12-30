using System;
using System.Collections.Generic;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 结算页面。<see cref="FinishLine"/> 会自动加，不用自己挂。
/// 每帧检查全局变量 <see cref="StageResult.Finished"/>，变成 true 就发奖励、打开页面。
/// 按键：Enter = 继续 (没有下一赛段就是重开)，R = 重开，Esc = 返回。
/// </summary>
public class ResultPage : Script
{
    [NoSerialize, HideInEditor]
    public FinishLine Line;

    private const int MaxRows = 7;
    private static readonly Color Accent = new Color(1.0f, 0.85f, 0.3f);
    private static readonly Color Dim = new Color(0.72f, 0.77f, 0.85f);

    private RaceManager _race;
    private Panel _root;
    private Panel _board;
    private Label _title, _name, _quote, _record, _reward;
    private readonly Label[] _rowNames = new Label[MaxRows];
    private readonly Label[] _rowTimes = new Label[MaxRows];
    private Button _menu, _next, _retry;
    private float _refresh;
    private bool _leaving;

    private bool HasNext => Line.NextScene.ID != Guid.Empty;

    /// <inheritdoc/>
    public override void OnUpdate()
    {
        if (_root == null)
        {
            if (StageResult.Finished)
                Open();
            return;
        }

        Layout();

        // 对手可能还没到终点，排行榜要继续更新
        _refresh -= Time.UnscaledDeltaTime;
        if (_refresh <= 0.0f)
            RefreshBoard();

        if (Input.GetKeyDown(KeyboardKeys.Return))
        {
            if (HasNext)
                Continue();
            else
                Retry();
        }
        else if (Input.GetKeyDown(KeyboardKeys.R))
            Retry();
        else if (Input.GetKeyDown(KeyboardKeys.Escape))
            BackToMenu();
    }

    /// <inheritdoc/>
    public override void OnDestroy()
    {
        _root?.Dispose();
        _root = null;
    }

    private void Open()
    {
        _race = Level.FindScript<RaceManager>();
        Screen.CursorLock = CursorLockMode.None;
        Screen.CursorVisible = true;

        // 奖励只在这里发一次
        int position = StageResult.Position;
        int money = Line.MoneyFor(position);
        bool alone = _race == null || _race.RacerCount <= 1;
        int omega = position == 1 && (!alone || StageResult.NewBest) ? Line.FirstPrizeOmega : 0;
        AddToWallet("Money", money);
        AddToWallet("SodiumFiber_Omega", omega);

        BuildUI(money, omega);
        RefreshBoard();
        Layout();
    }

    // 名字要和 Upgrade.cpp 里存档用的一样
    private static void AddToWallet(string key, int amount)
    {
        if (amount <= 0)
            return;
        int value = 0;
        SaveGame.LoadValue(key, ref value);
        SaveGame.SaveValue(key, value + amount);
    }

    // ---------------- 按钮 ----------------

    private void Continue() => Go(Line.NextScene.ID);

    private void Retry() => Go(Actor.Scene.ID);

    private void BackToMenu()
    {
        if (Line.MenuScene.ID == Guid.Empty)
            Debug.LogWarning("FinishLine: 没有设置 MenuScene，「返回」不知道去哪", Line);
        else
            Go(Line.MenuScene.ID);
    }

    private void Go(Guid scene)
    {
        if (_leaving)
            return;
        _leaving = true;
        Level.ChangeSceneAsync(scene);
    }

    // ---------------- 界面 ----------------

    private void BuildUI(int money, int omega)
    {
        _root = new Panel
        {
            BackgroundColor = new Color(0.03f, 0.05f, 0.1f, 0.88f),
            Parent = RootControl.GameRoot,
        };

        string stage = "stage." + Line.Stage;
        _title = AddLabel(_root, Tr.Format("stage.title", "Mount Lorentz: SS{0}", Line.Stage), Color.White, TextAlignment.Near);
        _name = AddLabel(_root, Tr.Get(stage + ".name", ""), Accent, TextAlignment.Near);
        _quote = AddLabel(_root, Tr.Get(stage + ".quote", ""), Dim, TextAlignment.Far);
        _quote.Wrapping = Tr.Language == TextLanguage.Chinese ? TextWrapping.WrapChars : TextWrapping.WrapWords;

        _board = new Panel
        {
            BackgroundColor = new Color(0.0f, 0.0f, 0.0f, 0.45f),
            Parent = _root,
        };
        for (int i = 0; i < MaxRows; i++)
        {
            _rowNames[i] = AddLabel(_board, "", Color.White, TextAlignment.Near);
            _rowTimes[i] = AddLabel(_board, "", Color.White, TextAlignment.Far);
        }

        string record = StageResult.NewBest
            ? Tr.Get("race.result.newbest", "New best time!")
            : Tr.Format("race.result.best", "Best: {0}", FormatMs(StageResult.BestMs));
        int total = Line.Stage > 1 ? StageResult.TotalMs(Line.Stage) : -1;
        if (total >= 0)
            record += "      " + Tr.Format("result.total", "Total: {0}", FormatMs(total));
        _record = AddLabel(_root, record, Accent, TextAlignment.Near);

        string reward = Tr.Format("result.reward", "Reward: ¥{0}", money.ToString("N0", System.Globalization.CultureInfo.InvariantCulture));
        if (omega > 0)
            reward += "\n" + Tr.Format("result.omega", "Sodium Fiber-Omega  {0}", omega);
        _reward = AddLabel(_root, reward, Color.White, TextAlignment.Near);

        _menu = AddButton(Tr.Get("result.menu", "Menu"), BackToMenu);
        _next = AddButton(Tr.Get("result.next", "Continue"), Continue);
        _next.Visible = HasNext;
        _retry = AddButton(Tr.Get("result.retry", "Restart"), Retry);
    }

    private static Label AddLabel(ContainerControl parent, string text, Color color, TextAlignment align)
    {
        return new Label
        {
            Text = text,
            TextColor = color,
            HorizontalAlignment = align,
            VerticalAlignment = TextAlignment.Near,
            Parent = parent,
        };
    }

    private Button AddButton(string text, Action clicked)
    {
        var button = new Button { Text = text, Parent = _root };
        button.Clicked += clicked;
        return button;
    }

    private void RefreshBoard()
    {
        _refresh = 0.25f;
        var rows = _race != null ? _race.GetRows() : new List<StageRow>();

        // 车太多放不下时，最后一行留给玩家
        int player = rows.FindIndex(r => r.IsPlayer);
        for (int i = 0; i < MaxRows; i++)
        {
            int rank = i == MaxRows - 1 && player >= MaxRows ? player : i;
            if (rank >= rows.Count)
            {
                _rowNames[i].Text = _rowTimes[i].Text = "";
                continue;
            }
            var row = rows[rank];
            _rowNames[i].Text = Tr.Format("result.row", "{0}.  {1}, {2}", RankText(rank + 1), row.Driver, row.Car);
            _rowTimes[i].Text = row.Finished ? RaceManager.FormatTime(row.Time) : Tr.Get("result.racing", "Racing...");
            _rowNames[i].TextColor = _rowTimes[i].TextColor = row.IsPlayer ? Accent : Color.White;
        }
    }

    // 中文写「第一名」，其他语言写数字
    private static string RankText(int rank)
    {
        const string digits = "一二三四五六七八九十";
        return Tr.Language == TextLanguage.Chinese && rank <= digits.Length ? digits[rank - 1].ToString() : rank.ToString();
    }

    private static string FormatMs(int ms) => RaceManager.FormatTime(ms / 1000.0f);

    // 每帧按屏幕大小摆放。比例照草图 (1600 x 1200)
    private void Layout()
    {
        var s = RootControl.GameRoot.Size;
        _root.Bounds = new Rectangle(Float2.Zero, s);
        float font = Mathf.Clamp(Mathf.Min(s.Y / 36.0f, s.X / 54.0f), 10.0f, 48.0f);
        float line = font * 1.9f;

        Place(_title, s.X * 0.036f, s.Y * 0.035f, s.X * 0.45f, line * 1.2f, font * 1.25f);
        Place(_name, s.X * 0.05f, s.Y * 0.1f, s.X * 0.43f, line, font);
        Place(_quote, s.X * 0.5f, s.Y * 0.055f, s.X * 0.464f, line * 3.0f, font * 0.85f);

        var board = new Rectangle(s.X * 0.18f, s.Y * 0.235f, s.X * 0.64f, s.Y * 0.41f);
        _board.Bounds = board;
        float rowHeight = board.Height / (MaxRows + 0.5f);
        float rowFont = Mathf.Min(font, rowHeight * 0.5f);
        for (int i = 0; i < MaxRows; i++)
        {
            float y = rowHeight * (i + 0.4f);
            Place(_rowNames[i], board.Width * 0.03f, y, board.Width * 0.66f, rowHeight, rowFont);
            Place(_rowTimes[i], board.Width * 0.7f, y, board.Width * 0.27f, rowHeight, rowFont);
        }

        Place(_record, s.X * 0.18f, s.Y * 0.665f, s.X * 0.64f, line, font * 0.9f);
        Place(_reward, s.X * 0.195f, s.Y * 0.755f, s.X * 0.45f, line * 2.5f, font);

        float w = s.X * 0.15f, h = s.Y * 0.055f, x = s.X * 0.72f;
        PlaceButton(_menu, x, s.Y * 0.75f, w, h, font);
        PlaceButton(_next, x, s.Y * 0.825f, w, h, font);
        PlaceButton(_retry, x, s.Y * 0.9f, w, h, font);
    }

    private static void Place(Label label, float x, float y, float width, float height, float size)
    {
        label.Bounds = new Rectangle(x, y, width, height);
        if (!Mathf.NearEqual(label.Font.Size, size))
            label.Font = new FontReference(label.Font.Font, size);
    }

    private static void PlaceButton(Button button, float x, float y, float width, float height, float size)
    {
        button.Bounds = new Rectangle(x, y, width, height);
        if (!Mathf.NearEqual(button.Font.Size, size))
            button.Font = new FontReference(button.Font.Font, size);
    }
}
