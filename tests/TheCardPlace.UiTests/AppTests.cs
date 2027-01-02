using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace TheCardPlace.UiTests;

/// <summary>
/// Drives the real app through UI Automation, the interface JAWS, NVDA and Narrator use, and
/// listens for the notifications they would speak. Each test starts the app with its own empty
/// settings folder and the Immediate pace, so the computer players move at once. Before every
/// keystroke the harness checks the app is the foreground window, and stops rather than type
/// into anything else.
/// </summary>
[Trait("Category", "UI")]
public sealed partial class AppTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    private Application _app;
    private readonly UIA3Automation _automation = new();
    private readonly ConcurrentQueue<string> _heard = new();
    private readonly string _settingsDir = Path.Combine(Path.GetTempPath(), "tcp-ui-" + Guid.NewGuid().ToString("N"));
    private Window _window;

    public AppTests()
    {
        Directory.CreateDirectory(_settingsDir);
        Start("Immediate");
    }

    /// <summary>
    /// Starts the app with a name, so speech is predictable, and the Immediate pace in every game
    /// but Hearts, which plays at the pace given.
    /// </summary>
    [MemberNotNull(nameof(_app), nameof(_window))]
    private void Start(string heartsPace)
    {
        File.WriteAllText(Path.Combine(_settingsDir, "settings.json"), """
            {
              "PlayerName": "Kelly",
              "Games": {
                "hearts": { "Pace": "HEARTS_PACE" }, "spades": { "Pace": "Immediate" }, "euchre": { "Pace": "Immediate" },
                "cribbage": { "Pace": "Immediate" }, "sheephead": { "Pace": "Immediate" }
              },
              "LastGame": "hearts"
            }
            """.Replace("HEARTS_PACE", heartsPace, StringComparison.Ordinal));
        var start = new ProcessStartInfo(FindExe()) { UseShellExecute = false };
        start.Environment["TCP_SETTINGS_DIR"] = _settingsDir;
        _app = Application.Launch(start);
        try
        {
            _window = WaitForMainWindow();
            _window.RegisterNotificationEvent(TreeScope.Subtree, (_, _, _, text, _) => _heard.Enqueue(text));
            BringToFront();
            WaitForFocus(e => e.Name == "Hearts, four players", "the games list");
        }
        catch
        {
            CloseApp();
            _automation.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The window, found by its process and title. FlaUI's own lookup gives up early on a slow
    /// first start (a cold VM, an emulated runtime), so this polls, and says so if the app died.
    /// </summary>
    private Window WaitForMainWindow()
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(45))
        {
            if (_app.HasExited) throw new InvalidOperationException($"The Card Place exited at start with code {_app.ExitCode}");
            try
            {
                var w = _app.GetMainWindow(_automation, TimeSpan.FromSeconds(2));
                if (w is not null && w.Title.Contains("The Card Place", StringComparison.Ordinal)) return w;
            }
            catch (COMException) { }
            Thread.Sleep(250);
        }
        throw new InvalidOperationException("The Card Place did not open a window in 45 seconds");
    }

    public void Dispose()
    {
        CloseApp();
        _automation.Dispose();
        try { Directory.Delete(_settingsDir, true); } catch (IOException) { }
    }

    private void CloseApp()
    {
        try
        {
            if (!_app.HasExited) _app.Kill();
        }
        catch (ArgumentException) { }
        _app.Dispose();
    }

    private static string FindExe()
    {
        // tests\TheCardPlace.UiTests\bin\<Configuration>\net10.0-windows10.0.19041.0 -> src\TheCardPlace\bin\<Configuration>\net10.0-windows10.0.19041.0
        var testDir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var configuration = testDir.Parent!.Name;
        var root = testDir.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        var bin = Path.Combine(root, "src", "TheCardPlace", "bin", configuration);
        var exe = Directory.Exists(bin) ? Directory.GetFiles(bin, "TheCardPlace.exe", SearchOption.AllDirectories).FirstOrDefault() : null;
        Assert.True(exe is not null, $"App not built under {bin}");
        return exe!;
    }

    // ---- keeping keystrokes inside the app ----

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private bool AppIsInFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        return pid == (uint)_app.ProcessId;
    }

    private void BringToFront()
    {
        var timer = Stopwatch.StartNew();
        var tries = 0;
        while (!AppIsInFront())
        {
            if (timer.Elapsed > Timeout) throw new InvalidOperationException("The app could not come to the front; not sending keys elsewhere");
            // Windows only lets a process that has had input bring another window forward. A test
            // runner started from a script has had none, so after the first try it taps Alt, which
            // counts as input and changes nothing in any window, then asks again.
            if (tries++ > 0)
            {
                Keyboard.Press(VirtualKeyShort.ALT);
                Keyboard.Release(VirtualKeyShort.ALT);
            }
            _window.SetForeground();
            Thread.Sleep(150);
        }
    }

    private void Send(params VirtualKeyShort[] keys)
    {
        if (!AppIsInFront()) throw new InvalidOperationException("Another window came to the front; stopped sending keys");
        if (keys.Length == 1) Keyboard.Press(keys[0]);
        else Keyboard.TypeSimultaneously(keys);
        if (keys.Length == 1) Keyboard.Release(keys[0]);
        Thread.Sleep(120);
    }

    private void Type(char c)
    {
        if (!AppIsInFront()) throw new InvalidOperationException("Another window came to the front; stopped sending keys");
        Keyboard.Type(c);
        Thread.Sleep(120);
    }

    private AutomationElement Focused() => _automation.FocusedElement();

    private AutomationElement WaitForFocus(Func<AutomationElement, bool> test, string what)
    {
        var timer = Stopwatch.StartNew();
        AutomationElement? f = null;
        while (timer.Elapsed < Timeout)
        {
            try
            {
                f = Focused();
                if (test(f)) return f;
            }
            catch (COMException) { }
            Thread.Sleep(100);
        }
        throw new Xunit.Sdk.XunitException($"Focus never reached {what}; it is on {Describe(f)}");
    }

    private string WaitToHear(Func<string, bool> test, string what)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < Timeout)
        {
            var hit = _heard.FirstOrDefault(test);
            if (hit is not null) return hit;
            Thread.Sleep(100);
        }
        throw new Xunit.Sdk.XunitException($"Never heard {what}. Heard: {string.Join(" | ", _heard)}");
    }

    private static string Describe(AutomationElement? e)
    {
        if (e is null) return "nothing";
        try { return $"{e.ControlType} '{e.Name}'"; }
        catch (COMException) { return "an element that went away"; }
    }

    private static readonly string[] Games =
        ["Hearts, four players", "Euchre, four players", "Spades, four players", "Cribbage, two players", "Sheephead, three to six players"];

    /// <summary>Picks a game the way a person does: Home, Down to it, Enter.</summary>
    private void StartGame(string listName, string windowTitle)
    {
        Send(VirtualKeyShort.HOME);
        WaitForFocus(e => e.Name == Games[0], "the first game");
        for (var i = 0; i < Array.IndexOf(Games, listName); i++) Send(VirtualKeyShort.DOWN);
        WaitForFocus(e => e.Name == listName, listName);
        Send(VirtualKeyShort.ENTER);
        var timer = Stopwatch.StartNew();
        while (!_window.Title.StartsWith(windowTitle, StringComparison.Ordinal) && timer.Elapsed < Timeout) Thread.Sleep(100);
        Assert.StartsWith(windowTitle, _window.Title, StringComparison.Ordinal);
    }

    /// <summary>Tab round the window once and return what each stop was.</summary>
    private List<AutomationElement> TabRing(int max = 25)
    {
        var first = Focused();
        var firstKey = Describe(first);
        var stops = new List<AutomationElement> { first };
        for (var i = 0; i < max; i++)
        {
            Send(VirtualKeyShort.TAB);
            var f = Focused();
            if (Describe(f) == firstKey) return stops;
            stops.Add(f);
        }
        throw new Xunit.Sdk.XunitException("Tab never came back round: " + string.Join(", ", stops.Select(Describe)));
    }

    // ---- the hub ----

    [Fact]
    public void Hub_tab_ring_holds_each_control_once_and_no_menu()
    {
        var ring = TabRing();
        var names = ring.Select(Describe).ToList();
        Assert.DoesNotContain(ring, e => e.ControlType == ControlType.MenuItem || e.ControlType == ControlType.MenuBar);
        Assert.Equal(names.Count, names.Distinct().Count());
        // The games list is one stop, however many games it holds.
        Assert.Single(ring, e => e.ControlType == ControlType.ListItem);
        Assert.Contains("Edit 'Your name'", names);
        Assert.Contains(ring, e => e.ControlType == ControlType.Button && e.Name == "Play Hearts");
    }

    [Fact]
    public void Arrows_move_through_the_games_and_the_details_follow()
    {
        Send(VirtualKeyShort.DOWN);
        WaitForFocus(e => e.Name == "Euchre, four players", "Euchre");
        Assert.NotNull(_window.FindFirstDescendant(cf => cf.ByName("Play Euchre")));
        Send(VirtualKeyShort.END);
        WaitForFocus(e => e.Name == "Sheephead, three to six players", "Sheephead");
        Assert.NotNull(_window.FindFirstDescendant(cf => cf.ByName("Players")));
    }

    [Fact]
    public void Help_menu_opens_the_licenses_with_their_text()
    {
        Send(VirtualKeyShort.ALT, VirtualKeyShort.KEY_H);
        WaitForFocus(e => e.ControlType == ControlType.MenuItem, "the Help menu");
        Type('l');
        WaitForFocus(e => e.ControlType == ControlType.ListItem && e.Name == "Jint", "the first license");
        var ring = TabRing();
        Assert.Equal(3, ring.Count);
        var text = ring.Single(e => e.Name == "Text").AsTextBox().Text;
        Assert.StartsWith("BSD 2-Clause License", text, StringComparison.Ordinal);
        Send(VirtualKeyShort.ESCAPE);
        WaitForFocus(e => e.Name == Games[0], "the games again");
    }

    // ---- a table ----

    [Fact]
    public void The_hand_is_one_tab_stop_and_arrows_move_card_by_card()
    {
        StartGame("Hearts, four players", "Hearts");
        var first = WaitForFocus(e => e.ControlType == ControlType.ListItem && e.Parent.Name == "Your hand", "a card");
        // The selection follows focus, so it isn't offered: Narrator said "selected" on every card.
        Assert.False(first.Patterns.SelectionItem.IsSupported);
        Assert.False(first.Parent.Patterns.Selection.IsSupported);
        Send(VirtualKeyShort.RIGHT);
        var second = WaitForFocus(e => e.Name != first.Name && e.Parent.Name == "Your hand", "the next card");
        Send(VirtualKeyShort.LEFT);
        WaitForFocus(e => e.Name == first.Name, "the first card again");
        Send(VirtualKeyShort.END);
        Send(VirtualKeyShort.HOME);
        WaitForFocus(e => e.Name == first.Name, "the first card after Home");
        Assert.NotEqual(first.Name, second.Name);

        var ring = TabRing();
        Assert.Single(ring, e => e.ControlType == ControlType.ListItem && e.Parent.Name == "Your hand");
        Assert.Single(ring, e => e.ControlType == ControlType.ListItem && e.Parent.Name == "Table");
        Assert.DoesNotContain(ring, e => e.ControlType == ControlType.MenuItem);
        Assert.DoesNotContain(ring, e => e.Name == "Last message");
        // Top to bottom: the status line, the table, the hand, then the button that moves the game on.
        var order = ring.Select(e => e.Name).ToList();
        Assert.True(order.IndexOf("Status") < ring.FindIndex(e => e.Parent.Name == "Table"));
    }

    [Fact]
    public void Choosing_three_cards_and_passing_gets_the_game_going()
    {
        StartGame("Hearts, four players", "Hearts");
        WaitForFocus(e => e.Parent.Name == "Your hand", "a card");
        _heard.Clear();
        for (var i = 0; i < 3; i++)
        {
            Send(VirtualKeyShort.SPACE);
            WaitForFocus(e => e.Name.EndsWith(", chosen", StringComparison.Ordinal), "a chosen card");
            Send(VirtualKeyShort.RIGHT);
        }
        WaitToHear(t => t.Contains("Three of three chosen", StringComparison.Ordinal), "the third card chosen");
        // N never passes; the Pass button is the next Tab stop after the hand.
        Type('n');
        Assert.NotNull(_window.FindFirstDescendant(cf => cf.ByName("Pass 3 of 3")));
        Send(VirtualKeyShort.TAB);
        WaitForFocus(e => e.Name == "Pass 3 of 3", "the Pass button");
        Send(VirtualKeyShort.ENTER);
        WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal) || t.Contains("passed you", StringComparison.Ordinal), "the pass and the play");
        WaitForFocus(e => e.Parent.Name == "Your hand", "the hand after passing");
    }

    [Fact]
    public void A_card_that_cannot_be_played_is_named_so_and_refused_aloud()
    {
        StartGame("Hearts, four players", "Hearts");
        WaitForFocus(e => e.Parent.Name == "Your hand", "a card");
        for (var i = 0; i < 3; i++) { Send(VirtualKeyShort.SPACE); Send(VirtualKeyShort.RIGHT); }
        Send(VirtualKeyShort.TAB);
        WaitForFocus(e => e.Name == "Pass 3 of 3", "the Pass button");
        Send(VirtualKeyShort.ENTER);
        // Play until a card is marked, looking along the hand with the arrows as a person would.
        // At Immediate pace each of our plays brings the turn straight back.
        for (var trick = 0; trick < 13; trick++)
        {
            WaitForFocus(e => e.Parent?.Name == "Your hand", "the hand");
            Send(VirtualKeyShort.HOME);
            for (var i = 0; i < 13; i++)
            {
                var f = Focused();
                if (f.Name.Contains("cannot be played", StringComparison.Ordinal))
                {
                    var name = f.Name;
                    _heard.Clear();
                    Send(VirtualKeyShort.ENTER);
                    WaitToHear(t => t.Contains("cannot be played, ", StringComparison.Ordinal), "the refusal");
                    Assert.Equal(name, Focused().Name);
                    return;
                }
                Send(VirtualKeyShort.RIGHT);
            }
            // Nothing marked: every card is playable, so play the first.
            Send(VirtualKeyShort.HOME);
            Send(VirtualKeyShort.ENTER);
            Thread.Sleep(400);
        }
        throw new Xunit.Sdk.XunitException("no unplayable card came up in a whole hand");
    }

    /// <summary>
    /// Playing the focused card takes it out of the hand. Focus must go to another card first:
    /// if it fell to the window even for a moment, JAWS would read the whole window.
    /// </summary>
    [Fact]
    public void Focus_never_falls_to_the_window_while_cards_are_played()
    {
        StartGame("Hearts, four players", "Hearts");
        WaitForFocus(e => e.Parent.Name == "Your hand", "a card");
        var landed = new ConcurrentQueue<string>();
        var handler = _automation.RegisterFocusChangedEvent(e =>
        {
            // Only the app's own focus: the VM's taskbar or a Windows notification is not ours.
            try { if (e.Properties.ProcessId.ValueOrDefault == _app.ProcessId) landed.Enqueue($"{e.ControlType}|{e.Name}"); }
            catch (COMException) { }
        });
        try
        {
            for (var i = 0; i < 3; i++) { Send(VirtualKeyShort.SPACE); Send(VirtualKeyShort.RIGHT); }
            Send(VirtualKeyShort.TAB);
            WaitForFocus(e => e.Name == "Pass 3 of 3", "the Pass button");
            _heard.Clear();
            Send(VirtualKeyShort.ENTER);
            for (var trick = 0; trick < 6; trick++)
            {
                // Wait for the turn to come back, so every Enter really plays a card.
                WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal), "the turn");
                _heard.Clear();
                WaitForFocus(e => e.Parent?.Name == "Your hand", "the hand");
                Send(VirtualKeyShort.HOME);
                for (var i = 0; i < 13 && Focused().Name.Contains("cannot be played", StringComparison.Ordinal); i++)
                    Send(VirtualKeyShort.RIGHT);
                Assert.DoesNotContain("cannot be played", Focused().Name, StringComparison.Ordinal);
                Send(VirtualKeyShort.ENTER);
            }
            Thread.Sleep(500);
        }
        finally
        {
            handler.Dispose();
        }
        // Only ever a card or a control: never the window, the page or a pane round the lists.
        var allowed = new[] { ControlType.ListItem, ControlType.Button, ControlType.ComboBox, ControlType.CheckBox };
        var stray = landed.Where(l => !allowed.Any(t => l.StartsWith($"{t}|", StringComparison.Ordinal))).ToList();
        Assert.True(stray.Count == 0, "Focus landed on " + string.Join(" ; ", stray) + "\nAll: " + string.Join(" ; ", landed));
        Assert.Contains(landed, l => l.StartsWith($"{ControlType.ListItem}|", StringComparison.Ordinal));
    }

    /// <summary>Passes three cards, so the play begins.</summary>
    private void PassThree()
    {
        WaitForFocus(e => e.Parent?.Name == "Your hand", "a card");
        for (var i = 0; i < 3; i++) { Send(VirtualKeyShort.SPACE); Send(VirtualKeyShort.RIGHT); }
        Send(VirtualKeyShort.TAB);
        WaitForFocus(e => e.Name == "Pass 3 of 3", "the Pass button");
        _heard.Clear();
        Send(VirtualKeyShort.ENTER);
    }

    /// <summary>A card's own name, without its state: "Nine of Diamonds".</summary>
    private static string CardOf(string name) => name.Split(',')[0];

    /// <summary>
    /// When a turn moves focus to another card, the card it leaves must not be renamed first:
    /// a screen reader reads the new name of whatever has focus, so "cannot be played" was heard
    /// for the wrong card just before the right one. It takes a pace with time between the plays,
    /// and focus resting at the far end of the hand, usually a suit that won't be led. A hand in
    /// which no card focus left was ever marked proves nothing, so another is played.
    /// </summary>
    [Fact]
    public void A_turn_moves_focus_before_the_card_it_leaves_is_renamed()
    {
        for (var hand = 0; hand < 5; hand++)
        {
            CloseApp();
            Start("Brisk");
            var (wrong, left, trace) = TurnsOfOneHand();
            Assert.True(wrong.Count == 0, $"Renamed while it had focus: {string.Join(" ; ", wrong)}\n{trace}");
            if (left > 0) return;
        }
        throw new Xunit.Sdk.XunitException("no card was marked after focus left it in five hands, so this proved nothing");
    }

    /// <summary>
    /// Plays twelve tricks, and returns the cards marked "cannot be played" while they had focus,
    /// how many were marked just after focus left them, and everything that happened.
    /// </summary>
    private (List<string> Wrong, int Left, string Trace) TurnsOfOneHand()
    {
        StartGame("Hearts, four players", "Hearts");
        // Numbered as they arrive, because asking for the name of what got focus takes a moment.
        var events = new ConcurrentQueue<(int Order, bool IsFocus, string Name)>();
        var arrived = 0;
        using var focus = _automation.RegisterFocusChangedEvent(e =>
        {
            var order = Interlocked.Increment(ref arrived);
            try { events.Enqueue((order, true, e.Name)); }
            catch (COMException) { }
        });
        using var names = _window.RegisterPropertyChangedEvent(TreeScope.Subtree, (_, _, value) =>
        {
            var order = Interlocked.Increment(ref arrived);
            if (value is string name) events.Enqueue((order, false, name));
        }, _automation.PropertyLibrary.Element.Name);
        PassThree();
        for (var trick = 0; trick < 12; trick++)
        {
            WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal), "the turn");
            Thread.Sleep(300);
            _heard.Clear();
            WaitForFocus(e => e.Parent?.Name == "Your hand", "the hand");
            // Usually already on a card that can be played. Not when our card won the trick and
            // the turn came straight back, ahead of the End below.
            if (Focused().Name.Contains("cannot be played", StringComparison.Ordinal))
            {
                Send(VirtualKeyShort.HOME);
                for (var i = 0; i < 13 && Focused().Name.Contains("cannot be played", StringComparison.Ordinal); i++)
                    Send(VirtualKeyShort.RIGHT);
            }
            Send(VirtualKeyShort.ENTER);
            Send(VirtualKeyShort.END);
        }
        Thread.Sleep(500);
        string has = "", had = "";
        var left = 0;
        var wrong = new List<string>();
        var trace = events.OrderBy(e => e.Order).ToList();
        foreach (var (_, isFocus, name) in trace)
        {
            if (isFocus) (had, has) = (has, CardOf(name));
            else if (!name.Contains("cannot be played", StringComparison.Ordinal)) continue;
            else if (CardOf(name) == has) wrong.Add(name);
            else if (CardOf(name) == had) left++;
        }
        return (wrong, left, string.Join("\n", trace.Select(e => (e.IsFocus ? "focus  " : "rename ") + e.Name)));
    }

    /// <summary>
    /// A new game in the middle of a hand puts focus on its first card and on no other on the way,
    /// even when the two hands share cards.
    /// </summary>
    [Fact]
    public void A_new_game_mid_hand_goes_straight_to_its_first_card()
    {
        StartGame("Hearts, four players", "Hearts");
        WaitForFocus(e => e.Parent?.Name == "Your hand", "a card");
        var landed = new ConcurrentQueue<string>();
        using var focus = _automation.RegisterFocusChangedEvent(e =>
        {
            try { if (e.ControlType == ControlType.ListItem) landed.Enqueue(CardOf(e.Name)); }
            catch (COMException) { }
        });
        for (var game = 0; game < 12; game++)
        {
            Send(VirtualKeyShort.HOME);
            for (var i = 0; i < 6; i++) Send(VirtualKeyShort.RIGHT);
            var before = CardOf(Focused().Name);
            landed.Clear();
            Send(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_N);
            WaitForFocus(e => e.Name == "No", "the question");
            Type('y');
            var first = WaitForFocus(e => e.Parent?.Name == "Your hand" && e.Properties.PositionInSet.ValueOrDefault == 1, "the first card");
            Thread.Sleep(400);
            var name = CardOf(first.Name);
            Assert.Equal(name, CardOf(Focused().Name));
            // The old card may get focus back as the question closes, before the new deal.
            var stray = landed.Where(l => l != name && l != before).ToList();
            Assert.True(stray.Count == 0, $"On the way to {name}, focus went to {string.Join(" ; ", stray)}");
        }
    }

    /// <summary>
    /// Keeps each element's name and position as they were when focus reached it. They come with
    /// the event, as a screen reader asks for them, and not from a question asked afterwards, when
    /// the list has already settled.
    /// </summary>
    private sealed class Arrivals : Interop.UIAutomationClient.IUIAutomationFocusChangedEventHandler
    {
        private const int NameId = 30005, PositionId = 30152, SizeId = 30153;
        public ConcurrentQueue<(string Name, int Position, int Size)> Seen { get; } = new();

        public static Interop.UIAutomationClient.IUIAutomationCacheRequest Wanted(Interop.UIAutomationClient.IUIAutomation automation)
        {
            var request = automation.CreateCacheRequest();
            foreach (var id in new[] { NameId, PositionId, SizeId }) request.AddProperty(id);
            return request;
        }

        public void HandleFocusChangedEvent(Interop.UIAutomationClient.IUIAutomationElement sender) =>
            Seen.Enqueue(((string)sender.GetCachedPropertyValue(NameId), (int)sender.GetCachedPropertyValue(PositionId), (int)sender.GetCachedPropertyValue(SizeId)));
    }

    /// <summary>
    /// The card focus reaches says its real place in the hand. The card focus leaves is still in
    /// the list at that moment, and it was counted: "1 of 14" for the first of thirteen.
    /// </summary>
    [Fact]
    public void A_card_that_gets_focus_says_its_place_in_the_hand()
    {
        StartGame("Hearts, four players", "Hearts");
        WaitForFocus(e => e.Parent?.Name == "Your hand", "a card");
        var arrivals = new Arrivals();
        var native = _automation.NativeAutomation;
        native.AddFocusChangedEventHandler(Arrivals.Wanted(native), arrivals);
        try
        {
            for (var game = 0; game < 8; game++)
            {
                Send(VirtualKeyShort.HOME);
                for (var i = 0; i < 6; i++) Send(VirtualKeyShort.RIGHT);
                Send(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_N);
                WaitForFocus(e => e.Name == "No", "the question");
                arrivals.Seen.Clear();
                Type('y');
                WaitForFocus(e => e.Parent?.Name == "Your hand" && e.Properties.PositionInSet.ValueOrDefault == 1, "the first card");
                Thread.Sleep(400);
                var last = arrivals.Seen.Last();
                Assert.Equal((last.Name, 1, 13), last);
            }
            PassThree();
            for (var held = 13; held > 2; held--)
            {
                WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal), "the turn");
                Thread.Sleep(300);
                _heard.Clear();
                arrivals.Seen.Clear();
                Send(VirtualKeyShort.ENTER);
                WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal), "the next turn");
                Thread.Sleep(300);
                var cards = arrivals.Seen.Where(a => a.Size > 0).ToList();
                Assert.NotEmpty(cards);
                Assert.All(cards, a => Assert.Equal((a.Name, held - 1), (a.Name, a.Size)));
                Assert.All(cards, a => Assert.InRange(a.Position, 1, held - 1));
            }
        }
        finally
        {
            native.RemoveFocusChangedEventHandler(arrivals);
        }
    }

    private static bool InLog(AutomationElement e) => e.ControlType == ControlType.ListItem && e.Parent?.Name == "Game log";

    /// <summary>
    /// Goes to the newest line with G, reads down to the third, goes back to the hand and plays
    /// three tricks, so that newer lines push the third out of sight. Returns how many lines the
    /// log held when it was left.
    /// </summary>
    private int ReadThreeLinesThenPlayThreeTricks()
    {
        Type('g');
        WaitForFocus(e => InLog(e) && e.Properties.PositionInSet.ValueOrDefault == 1, "the newest line, by G");
        Send(VirtualKeyShort.DOWN);
        Send(VirtualKeyShort.DOWN);
        var size = WaitForFocus(e => InLog(e) && e.Properties.PositionInSet.ValueOrDefault == 3, "the third line").Properties.SizeOfSet.Value;
        Send(VirtualKeyShort.ALT, VirtualKeyShort.KEY_Y);
        for (var trick = 0; trick < 3; trick++)
        {
            WaitForFocus(e => e.Parent?.Name == "Your hand", "the hand");
            _heard.Clear();
            Send(VirtualKeyShort.ENTER);
            WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal), "the next turn");
            Thread.Sleep(200);
        }
        return size;
    }

    /// <summary>G goes to the newest line of the log however much has been added since it was read.</summary>
    [Fact]
    public void G_goes_to_the_newest_line_of_the_log_every_time()
    {
        StartGame("Hearts, four players", "Hearts");
        PassThree();
        WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal), "the turn");
        for (var round = 0; round < 3; round++) ReadThreeLinesThenPlayThreeTricks();
        Type('g');
        WaitForFocus(e => InLog(e) && e.Properties.PositionInSet.ValueOrDefault == 1, "the newest line, by G");
    }

    /// <summary>
    /// Tab, Shift+Tab and Alt+L go back to the line that was left, even one out of sight, and no
    /// other line gets focus on the way.
    /// </summary>
    [Fact]
    public void Tab_goes_back_to_the_line_of_the_log_that_was_left()
    {
        StartGame("Hearts, four players", "Hearts");
        PassThree();
        WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal), "the turn");
        var size = ReadThreeLinesThenPlayThreeTricks();
        var arrivals = new Arrivals();
        var native = _automation.NativeAutomation;
        native.AddFocusChangedEventHandler(Arrivals.Wanted(native), arrivals);
        try
        {
            void Reach(string how, params VirtualKeyShort[] keys)
            {
                Send(VirtualKeyShort.ALT, VirtualKeyShort.KEY_Y);
                WaitForFocus(e => e.Parent?.Name == "Your hand", "the hand");
                arrivals.Seen.Clear();
                for (var i = 0; i < 15 && !InLog(Focused()); i++) Send(keys);
                var line = WaitForFocus(InLog, "the log, by " + how);
                var total = line.Properties.SizeOfSet.Value;
                Assert.Equal((how, 3 + total - size), (how, line.Properties.PositionInSet.Value));
                Thread.Sleep(300);
                // The log is the only list with this many items.
                Assert.Single(arrivals.Seen, a => a.Size == total);
            }
            Reach("Tab", VirtualKeyShort.TAB);
            Reach("Shift+Tab", VirtualKeyShort.SHIFT, VirtualKeyShort.TAB);
            Reach("Alt+L", VirtualKeyShort.ALT, VirtualKeyShort.KEY_L);

            // A screen reader can put focus on a line by itself. It gets that line, and Tab goes back to it.
            var leftAt = Focused().Properties.PositionInSet.Value;
            Send(VirtualKeyShort.ALT, VirtualKeyShort.KEY_Y);
            WaitForFocus(e => e.Parent?.Name == "Your hand", "the hand");
            var other = _window.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
                .First(e => InLog(e) && !e.IsOffscreen && e.Properties.PositionInSet.Value != leftAt);
            var place = other.Properties.PositionInSet.Value;
            other.Focus();
            Assert.Equal(place, WaitForFocus(InLog, "the line a screen reader asked for").Properties.PositionInSet.Value);
            Send(VirtualKeyShort.ALT, VirtualKeyShort.KEY_Y);
            WaitForFocus(e => e.Parent?.Name == "Your hand", "the hand");
            for (var i = 0; i < 15 && !InLog(Focused()); i++) Send(VirtualKeyShort.TAB);
            Assert.Equal(place, WaitForFocus(InLog, "the log, by Tab again").Properties.PositionInSet.Value);
        }
        finally
        {
            native.RemoveFocusChangedEventHandler(arrivals);
        }
    }

    /// <summary>
    /// Lines with the same words are separate items, each with its own place in the log. Nearly
    /// every game repeats a line by its eleventh trick; one that doesn't is played again.
    /// </summary>
    [Fact]
    public void Every_line_of_the_log_has_its_own_position()
    {
        for (var game = 0; game < 3; game++)
        {
            if (game > 0)
            {
                CloseApp();
                Start("Immediate");
            }
            StartGame("Hearts, four players", "Hearts");
            PassThree();
            for (var trick = 0; trick < 10; trick++)
            {
                WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal), "the turn");
                _heard.Clear();
                WaitForFocus(e => e.Parent?.Name == "Your hand", "the hand");
                Send(VirtualKeyShort.ENTER);
            }
            WaitToHear(t => t.Contains("Your turn", StringComparison.Ordinal), "the turn");
            Type('g');
            var line = WaitForFocus(e => e.Parent?.Name == "Game log", "the log");
            var size = line.Properties.SizeOfSet.Value;
            var seen = new List<string>();
            for (var i = 1; i <= size; i++)
            {
                line = WaitForFocus(e => e.Parent?.Name == "Game log" && e.Properties.PositionInSet.ValueOrDefault == i, $"line {i} of the log");
                Assert.NotEqual(string.Empty, line.Name);
                seen.Add(line.Name);
                Send(VirtualKeyShort.DOWN);
            }
            if (seen.Distinct().Count() < seen.Count) return;
        }
        throw new Xunit.Sdk.XunitException("no game repeated a line, so this proved nothing");
    }

    [Fact]
    public void Review_keys_and_the_status_bar_keys_speak_without_moving_focus()
    {
        StartGame("Hearts, four players", "Hearts");
        var card = WaitForFocus(e => e.Parent.Name == "Your hand", "a card");
        _heard.Clear();
        Type('h');
        WaitToHear(t => t.Contains("clubs, ", StringComparison.OrdinalIgnoreCase) || t.Contains("club, ", StringComparison.OrdinalIgnoreCase), "the hand read out");
        Assert.Equal(card.Name, Focused().Name);
        _heard.Clear();
        Send(VirtualKeyShort.CONTROL, VirtualKeyShort.F9);
        var statusBar = (_window.FindFirstDescendant(cf => cf.ByName("Last message")) ?? throw new Xunit.Sdk.XunitException("no status bar")).AsTextBox();
        WaitToHear(t => t == statusBar.Text, "the status bar read again");
        Send(VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.F9);
        WaitForFocus(e => e.Name == "Last message", "the status bar");
        Send(VirtualKeyShort.ESCAPE);
        WaitForFocus(e => e.Name == card.Name, "back where we were");
    }

    [Fact]
    public void Leaving_a_table_asks_and_no_keeps_the_game()
    {
        StartGame("Hearts, four players", "Hearts");
        WaitForFocus(e => e.Parent.Name == "Your hand", "a card");
        Send(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
        var dialog = Retry.WhileNull(() => _window.ModalWindows.FirstOrDefault(), Timeout).Result
                     ?? throw new Xunit.Sdk.XunitException("no question was asked");
        Assert.Equal("Leave this table?", dialog.Title);
        WaitForFocus(e => e.Name == "No", "No, the safe default");
        Send(VirtualKeyShort.ENTER);
        WaitForFocus(e => e.Parent?.Name == "Your hand", "the hand again");
        Assert.StartsWith("Hearts", _window.Title, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Hearts, four players", "Hearts")]
    [InlineData("Euchre, four players", "Euchre")]
    [InlineData("Spades, four players", "Spades")]
    [InlineData("Cribbage, two players", "Cribbage")]
    [InlineData("Sheephead, three to six players", "Sheephead")]
    public void Every_game_opens_with_focus_on_something_to_do(string listName, string title)
    {
        StartGame(listName, title);
        var f = WaitForFocus(e => e.Parent?.Name == "Your hand" || e.ControlType is ControlType.Button or ControlType.ComboBox,
            "the hand, a choice or the button");
        Assert.NotEqual(string.Empty, f.Name);
        var status = (_window.FindFirstDescendant(cf => cf.ByAutomationId("StatusLine")) ?? throw new Xunit.Sdk.XunitException("no status line")).AsTextBox();
        Assert.False(string.IsNullOrWhiteSpace(status.Text));
        var ring = TabRing();
        Assert.DoesNotContain(ring, e => e.ControlType == ControlType.MenuItem);
        // The hand is one stop: a card, or before the deal (cribbage starts with the cut) the empty list.
        Assert.Equal(1, ring.Count(e => (e.ControlType == ControlType.ListItem && e.Parent?.Name == "Your hand")
                                        || (e.ControlType == ControlType.List && e.Name == "Your hand")));
        Assert.All(ring, e => Assert.False(string.IsNullOrEmpty(e.Name), $"a {e.ControlType} with no name"));
    }
}
