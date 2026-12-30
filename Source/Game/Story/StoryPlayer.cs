using System;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 剧情播放器 (像放 PPT)。挂在 Story 场景里任何一个 Actor 上：
/// 第一次打开游戏 → 问玩家名字 → 一页一页放剧情 → 进入 <see cref="NextScene"/> (主页)。
/// 已经看过的话直接进主页。
/// 操作：点鼠标 / 空格 / 回车 = 下一页，← / Backspace = 上一页，右上角「跳过」。
/// </summary>
public class StoryPlayer : Script
{
    [Tooltip("要放的剧情 (Game.StoryScene 的 Json Asset)，例如 Content/Story/Intro")]
    public JsonAsset Story;

    [Tooltip("页面没有图时用的占位图")]
    public Texture Placeholder;

    [Tooltip("放完后去的场景 (主页)")]
    public SceneReference NextScene;

    [Tooltip("开始前先问玩家名字")]
    public bool AskName = true;

    [Tooltip("只放一次：看过后再打开游戏直接去 NextScene")]
    public bool OnlyOnce = true;

    [Tooltip("存档里记录“看过了”的名字。每段剧情用不同的名字")]
    public string SeenKey = "story_intro_seen";

    [Tooltip("打字速度 (每秒几个字)。0 = 一下子全部显示")]
    [Limit(0, 200)]
    public float CharsPerSecond = 40.0f;

    [Limit(8, 64)]
    public float FontSize = 24.0f;

    private static readonly Color Accent = new Color(1.0f, 0.85f, 0.3f);

    // 字号和边距按屏幕大小放大
    private float _scale = 1.0f;
    private float Margin => 20.0f * _scale;
    private float Size => FontSize * _scale;

    private StorySlide[] _slides;
    private int _index;
    private string _fullText = string.Empty;
    private float _shown; // 打字效果：已经显示了几个字
    private bool _typing;
    private bool _onNamePage;
    private bool _finished;
    private int _ignoreInputFrames;
    private Action _pending;

    // 控件
    private Panel _root;
    private Image _image;
    private Panel _textBox;
    private Label _speaker;
    private Label _text;
    private Label _hint;
    private Button _skip;
    private Button _back;
    // 起名字页
    private Panel _namePanel;
    private TextBox _nameInput;
    private Button _nameOk;

    /// <summary>
    /// 用代码给的页 (例如 StoryGenerator 生成的)，不用 <see cref="Story"/>。
    /// 要在脚本开始 (OnStart) 之前设置。这时不问名字、不记“看过了”，没有 NextScene 就放完关掉。
    /// </summary>
    [NoSerialize, HideInEditor]
    public StorySlide[] SlidesOverride;

    /// <summary>剧情放完时触发 (在切场景之前)。</summary>
    public event Action Finished;

    /// <inheritdoc/>
    public override void OnStart()
    {
        if (SlidesOverride != null && SlidesOverride.Length > 0)
        {
            _slides = SlidesOverride;
            BuildUI();
            ShowSlide(0);
            return;
        }

        int seen = 0;
        if (OnlyOnce && SaveGame.LoadValue(SeenKey, ref seen) && seen != 0)
        {
            GoNext();
            return;
        }

        _slides = Story?.GetInstance<StoryScene>()?.Slides;
        if (_slides == null || _slides.Length == 0)
            _slides = new[] { new StorySlide { TextZh = "qaz", TextEn = "qaz" } };

        BuildUI();
        if (AskName)
            ShowNamePage();
        else
            ShowSlide(0);
    }

    /// <inheritdoc/>
    public override void OnDestroy()
    {
        _root?.Dispose();
        _root = null;
    }

    /// <inheritdoc/>
    public override void OnUpdate()
    {
        if (_root == null)
            return;
        if (_pending != null)
        {
            var action = _pending;
            _pending = null;
            action();
        }
        if (_root == null)
            return;

        if (Mathf.Abs(ScreenFit.Scale - _scale) > 0.01f)
            Rebuild();
        Layout();

        if (_onNamePage)
        {
            if (Input.GetKeyDown(KeyboardKeys.Return))
                ConfirmName();
            return;
        }

        if (_typing)
        {
            _shown += Time.UnscaledDeltaTime * CharsPerSecond;
            if (CharsPerSecond <= 0 || _shown >= _fullText.Length)
                StopTyping();
            else
                _text.Text = _fullText.Substring(0, (int)_shown);
        }

        if (_ignoreInputFrames > 0)
        {
            _ignoreInputFrames--;
            return;
        }

        bool overButton = _skip.IsMouseOver || _back.IsMouseOver;
        if ((Input.GetMouseButtonDown(MouseButton.Left) && !overButton) || Input.GetKeyDown(KeyboardKeys.Spacebar) || Input.GetKeyDown(KeyboardKeys.Return))
            Next();
        else if (Input.GetKeyDown(KeyboardKeys.ArrowLeft) || Input.GetKeyDown(KeyboardKeys.Backspace))
            Previous();
    }

    // ---------------- 流程 ----------------

    private void ShowNamePage()
    {
        _onNamePage = true;
        _textBox.Visible = false;
        _skip.Visible = false;
        _back.Visible = false;
        SetImage(null);

        _namePanel = new Panel
        {
            BackgroundColor = new Color(0.05f, 0.07f, 0.12f, 0.92f),
            Parent = _root,
        };
        var title = new Label
        {
            Text = Tr.Get("story.ask_name", "What's your name?"),
            TextColor = Accent,
            HorizontalAlignment = TextAlignment.Center,
            Bounds = new Rectangle(Margin, Margin, 440 * _scale, Size * 1.8f),
            Parent = _namePanel,
        };
        title.Font = new FontReference(title.Font.Font, Size * 1.2f);

        _nameInput = new TextBox
        {
            Text = PlayerProfile.Name,
            WatermarkText = PlayerProfile.DefaultName,
            MaxLength = PlayerProfile.MaxNameLength,
            IsMultiline = false,
            Bounds = new Rectangle(Margin, Margin + Size * 2.2f, 440 * _scale, Size * 1.8f),
            Parent = _namePanel,
        };
        _nameInput.Font = new FontReference(_nameInput.Font.Font, Size);

        var limit = new Label
        {
            Text = Tr.Format("story.name_limit", "Up to {0} characters", PlayerProfile.MaxNameLength),
            TextColor = new Color(0.7f, 0.7f, 0.7f),
            HorizontalAlignment = TextAlignment.Center,
            Bounds = new Rectangle(Margin, Margin + Size * 4.1f, 440 * _scale, Size * 1.2f),
            Parent = _namePanel,
        };
        limit.Font = new FontReference(limit.Font.Font, Size * 0.7f);

        _nameOk = new Button
        {
            Text = Tr.Get("story.name_ok", "OK"),
            Bounds = new Rectangle(Margin + 120 * _scale, Margin + Size * 5.6f, 200 * _scale, Size * 2.0f),
            Parent = _namePanel,
        };
        _nameOk.Font = new FontReference(_nameOk.Font.Font, Size);
        _nameOk.Clicked += () => _pending = ConfirmName;

        _namePanel.Size = new Float2(440 * _scale + Margin * 2, Margin * 2 + Size * 7.6f);
        _nameInput.Focus();
        _nameInput.SelectAll();
    }

    private void ConfirmName()
    {
        if (!_onNamePage)
            return;
        PlayerProfile.Name = _nameInput.Text;
        _onNamePage = false;
        _namePanel.Dispose();
        _namePanel = null;
        _nameInput = null;
        _textBox.Visible = true;
        _skip.Visible = true;
        _back.Visible = true;
        ShowSlide(0);
    }

    private void ShowSlide(int index)
    {
        _index = Mathf.Clamp(index, 0, _slides.Length - 1);
        var slide = _slides[_index];

        SetImage(slide.Image != null ? slide.Image : Placeholder);

        var speaker = slide.Speaker;
        _speaker.Text = string.IsNullOrEmpty(speaker) ? string.Empty : speaker.Replace("{name}", PlayerProfile.Name);
        _fullText = (slide.Text ?? string.Empty).Replace("{name}", PlayerProfile.Name);
        _shown = 0;
        _typing = true;
        _text.Text = string.Empty;
        _hint.Text = $"{_index + 1} / {_slides.Length}";
        _back.Enabled = _index > 0;
        _ignoreInputFrames = 1;
    }

    private void StopTyping()
    {
        _typing = false;
        _text.Text = _fullText;
    }

    private void Next()
    {
        if (_typing)
        {
            StopTyping(); // 还在打字：先把这一页的字全部显示出来
            return;
        }
        if (_index + 1 < _slides.Length)
            ShowSlide(_index + 1);
        else
            Finish();
    }

    private void Previous()
    {
        if (_index > 0)
            ShowSlide(_index - 1);
    }

    private void Finish()
    {
        if (_finished)
            return;
        _finished = true;
        if (SlidesOverride == null)
            SaveGame.SaveValue(SeenKey, 1);
        Finished?.Invoke();
        _root?.Dispose();
        _root = null;
        GoNext();
    }

    private void GoNext()
    {
        if (NextScene.ID == Guid.Empty)
        {
            // 代码给的剧情 (比赛中弹出的)：放完就回到游戏
            if (SlidesOverride != null)
                return;
            Debug.LogWarning("StoryPlayer: no NextScene assigned.", this);
            return;
        }
        Level.ChangeSceneAsync(NextScene.ID);
    }

    // ---------------- 界面 ----------------

    // 屏幕大小变了：按新的大小重新生成，停在同一页
    private void Rebuild()
    {
        string name = _nameInput?.Text;
        _root.Dispose();
        _namePanel = null;
        _nameInput = null;
        BuildUI();
        if (_onNamePage)
        {
            ShowNamePage();
            _nameInput.Text = name;
        }
        else
            ShowSlide(_index);
    }

    private void BuildUI()
    {
        _scale = ScreenFit.Scale;
        _root = new Panel
        {
            BackgroundColor = Color.Black,
            Parent = RootControl.GameRoot,
        };
        _image = new Image
        {
            KeepAspectRatio = true,
            Parent = _root,
        };

        _textBox = new Panel
        {
            BackgroundColor = new Color(0.03f, 0.05f, 0.1f, 0.88f),
            Parent = _root,
        };
        _speaker = new Label
        {
            TextColor = Accent,
            HorizontalAlignment = TextAlignment.Near,
            Parent = _textBox,
        };
        _speaker.Font = new FontReference(_speaker.Font.Font, Size * 1.05f);
        _text = new Label
        {
            TextColor = Color.White,
            HorizontalAlignment = TextAlignment.Near,
            VerticalAlignment = TextAlignment.Near,
            Wrapping = Tr.Language == TextLanguage.Chinese ? TextWrapping.WrapChars : TextWrapping.WrapWords,
            Parent = _textBox,
        };
        _text.Font = new FontReference(_text.Font.Font, Size);
        _hint = new Label
        {
            TextColor = new Color(0.6f, 0.6f, 0.6f),
            HorizontalAlignment = TextAlignment.Far,
            Parent = _textBox,
        };
        _hint.Font = new FontReference(_hint.Font.Font, Size * 0.7f);

        _skip = new Button { Text = Tr.Get("story.skip", "Skip"), Parent = _root };
        _skip.Font = new FontReference(_skip.Font.Font, Size * 0.8f);
        _skip.Clicked += () => _pending = Finish;
        _back = new Button { Text = Tr.Get("story.back", "Back"), Parent = _root };
        _back.Font = new FontReference(_back.Font.Font, Size * 0.8f);
        _back.Clicked += () => _pending = Previous;

        Layout();
    }

    private void SetImage(Texture texture)
    {
        _image.Brush = texture != null ? new TextureBrush(texture) : null;
    }

    // 每帧按屏幕大小摆放 (窗口大小会变)
    private void Layout()
    {
        var screen = RootControl.GameRoot.Size;
        _root.Bounds = new Rectangle(Float2.Zero, screen);

        float boxHeight = Mathf.Max(Size * 6.5f, screen.Y * 0.26f);
        _image.Bounds = new Rectangle(0, 0, screen.X, screen.Y);
        _textBox.Bounds = new Rectangle(0, screen.Y - boxHeight, screen.X, boxHeight);

        float inner = screen.X - Margin * 4;
        _speaker.Bounds = new Rectangle(Margin * 2, Margin * 0.6f, inner, Size * 1.5f);
        _text.Bounds = new Rectangle(Margin * 2, Margin * 0.6f + Size * 1.7f, inner, boxHeight - Size * 3.2f - Margin);
        _hint.Bounds = new Rectangle(Margin * 2, boxHeight - Size * 1.2f - Margin * 0.4f, inner, Size * 1.2f);

        float buttonW = Size * 4.5f;
        float buttonH = Size * 1.6f;
        _skip.Bounds = new Rectangle(screen.X - buttonW - Margin, Margin, buttonW, buttonH);
        _back.Bounds = new Rectangle(screen.X - buttonW * 2 - Margin * 1.5f, Margin, buttonW, buttonH);

        if (_namePanel != null)
            _namePanel.Location = new Float2((screen.X - _namePanel.Width) * 0.5f, (screen.Y - _namePanel.Height) * 0.5f);
    }
}
