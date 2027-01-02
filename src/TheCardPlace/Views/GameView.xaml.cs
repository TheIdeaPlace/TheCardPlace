using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using TheCardPlace.Play;

namespace TheCardPlace.App.Views;

/// <summary>
/// One table, for any of the five games. It draws what the session offers and sends key presses
/// back; it knows nothing of any game's rules.
/// </summary>
public partial class GameView : UserControl
{
    /// <summary>
    /// No automation element for the page itself: its controls sit straight under the window.
    /// The page has no name, so JAWS made one from all the text in it ("Status ... Table Your
    /// hand On the table Scores ... Game log") and read it out whenever the cards changed.
    /// </summary>
    protected override AutomationPeer? OnCreateAutomationPeer() => null;

    private readonly MainWindow _window;
    private readonly ObservableCollection<HandItem> _hand = [];
    private readonly ObservableCollection<SeatItem> _seats = [];
    private readonly ObservableCollection<LogLine> _log = [];
    private readonly Dictionary<string, FrameworkElement> _secondary = [];
    private string _scoreShape = "", _historyShape = "";
    private bool _refreshQueued;
    private Action? _pendingFocus;
    private string? _pendingCard;
    private readonly ObservableCollection<RowItem> _scores = [];
    private readonly ObservableCollection<RowItem> _history = [];
    private readonly ObservableCollection<RowItem> _lines = [];

    public GameView(MainWindow window, GameSession session)
    {
        _window = window;
        Session = session;
        InitializeComponent();
        HandList.ItemsSource = _hand;
        TableList.ItemsSource = _seats;
        LogList.ItemsSource = _log;
        PreviewKeyDown += View_PreviewKeyDown;
        PreviewTextInput += View_PreviewTextInput;
        session.Changed += QueueRefresh;
        // A turn's focus move waits for the redraw that goes with it, and runs inside it, before
        // the other cards and the controls are renamed: "cannot be played" and "Play a card" land
        // only once focus has left, so neither is read out on the way to the card.
        session.FocusCardRequested += id =>
        {
            _pendingFocus = () => FocusCard(id);
            _pendingCard = id;
            QueueRefresh();
        };
        session.FocusChoicesRequested += () =>
        {
            _pendingFocus = FocusChoices;
            _pendingCard = null;
            QueueRefresh();
        };
    }

    public GameSession Session { get; }

    /// <summary>
    /// A turn moves focus to the cards or the choices, but not out of a menu the player has open
    /// or a dialog in front: that would close the menu under them. The turn is still announced.
    /// </summary>
    private bool MayMoveFocus => _window.IsActive && !_window.MenuHasFocus;


    /// <summary>
    /// A choice's label, without an access key: the choices are reached with Tab from the hand
    /// and get focus when it's the player's turn, and a key letter was read out ("cap eye").
    /// </summary>
    private static string ChoiceLabel(string title) => title.Replace("_", "__");

    /// <summary>
    /// Deals, draws the table, and puts focus in it straight away: on the card or choice the
    /// turn asked for, else the hand. Called once the view is on screen and laid out.
    /// </summary>
    public void Begin()
    {
        Session.Start();
        Refresh();
        if (!IsKeyboardFocusWithin) FocusHand();
    }

    public void NewGame()
    {
        Session.NewGame();
        // If the player acts first, the new game's turn has already asked for focus (the bid,
        // Pick up the blind) and Refresh moves it there; only otherwise does it go to the hand.
        var turnAsked = _pendingFocus is not null;
        Refresh();
        if (!turnAsked) FocusHand();
    }

    // ---- drawing ----

    /// <summary>
    /// The session may change several times in one burst of computer turns; draw once, after the
    /// burst, rather than for each.
    /// </summary>
    private void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _refreshQueued = false;
            Refresh();
        });
    }

    public void Refresh()
    {
        StatusLine.Text = SpokenText.Plain(Session.Status);
        TableNote.Text = SpokenText.Plain(Session.TableNote);
        TableNote.Visibility = Session.TableNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // A turn that asks for the choices (the bid, Pick up the blind) takes focus to them
        // before the hand changes, so a new hand never puts focus on a card on the way.
        var focus = _pendingFocus;
        _pendingFocus = null;
        if (!MayMoveFocus) focus = null;
        if (focus == FocusChoices)
        {
            _pendingCard = null;
            RefreshControls();
            FocusChoices();
            focus = null;
        }
        RefreshHand(turnMovesFocus: focus is not null);
        RefreshSeats();
        _pendingCard = null;
        RefreshControls();
        RefreshTable(ScoresList, ScoresGrid, Session.Scores, ref _scoreShape, _scores);
        ScoresLabel.Content = "_" + Session.Scores.Title.Replace("_", "__");
        RefreshTable(HistoryList, HistoryGrid, Session.History, ref _historyShape, _history);
        HistoryLabel.Content = Session.History.Title.Length > 0 ? AccessText(Session.History.Title, 'p') : "Hands _played";
        RefreshLog();
        RefreshLines();
        // A list with no items has no item to take focus, so Tab would skip it. Until it has
        // some, the list itself is the stop, so it can still be found and heard to be empty.
        foreach (var list in new ItemsControl[] { HandList, TableList, LinesList, ScoresList, HistoryList, LogList })
            list.IsTabStop = list.Items.Count == 0;
    }

    private void RefreshLines()
    {
        var lines = new[] { Session.TableNote }.Concat(Session.TableLines).Where(l => l.Length > 0).Select(SpokenText.Plain).ToList();
        if (!ReferenceEquals(LinesList.ItemsSource, _lines)) LinesList.ItemsSource = _lines;
        Sync(_lines, lines.Count, (item, i) => item.Update([lines[i]], lines[i]), LinesList);
    }

    /// <summary>Puts the access key on the given letter if the title has it, else leaves it bare.</summary>
    private static string AccessText(string title, char key)
    {
        var t = title.Replace("_", "__");
        var i = t.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        return i < 0 ? t : t.Insert(i, "_");
    }

    /// <summary>
    /// Brings the hand up to date, moving focus at most once: to the card the turn asked for when
    /// <paramref name="turnMovesFocus"/>, or to another card when the one with focus is leaving.
    /// Focus moves once every card is in place, and the card it goes to is the only old one
    /// updated before it. The one it leaves is renamed or removed after, so a screen reader never
    /// reads the wrong card, and focus never falls to the window, which JAWS would read whole.
    /// </summary>
    private void RefreshHand(bool turnMovesFocus)
    {
        var cards = Session.Hand;
        var byId = cards.ToDictionary(c => c.Id);
        var asked = _pendingCard is { } p && byId.ContainsKey(p) ? p : null;
        var focused = FocusedCard;
        var leaving = focused is not null && !byId.ContainsKey(focused.Id) ? focused : null;

        string? target = null;
        if (leaving is not null)
        {
            // The turn's card, else the next card that stays, else the one before, else the first
            // of a whole new hand. None when the hand is now empty.
            var at = _hand.IndexOf(leaving);
            target = asked
                     ?? _hand.Skip(at + 1).FirstOrDefault(h => byId.ContainsKey(h.Id))?.Id
                     ?? _hand.Take(at).LastOrDefault(h => byId.ContainsKey(h.Id))?.Id
                     ?? cards.FirstOrDefault()?.Id;
        }
        else if (turnMovesFocus) target = asked;

        // Everything in place, with the card that is leaving still there to hold focus. New cards
        // come in complete. The focused card is never moved (a Euchre hand re-sorted once trump
        // is named).
        for (var i = _hand.Count - 1; i >= 0; i--)
            if (!byId.ContainsKey(_hand[i].Id) && _hand[i] != leaving) _hand.RemoveAt(i);
        var order = cards.Select(c => c.Id).ToList();
        if (leaving is not null) order.Insert(Math.Min(_hand.IndexOf(leaving), order.Count), leaving.Id);
        ListOrder.InOrder(order, () => _hand.Count, i => _hand[i].Id, _hand.Move, (i, id) =>
        {
            var item = new HandItem(id);
            item.Update(byId[id]);
            _hand.Insert(i, item);
        }, focused?.Id);
        // Numbered before focus moves, without the card that is leaving.
        for (var i = 0; i < cards.Count; i++) _hand.First(h => h.Id == cards[i].Id).Place(i + 1, cards.Count);

        if (target is not null)
        {
            _hand.First(h => h.Id == target).Update(byId[target]);
            FocusCard(target);
        }
        else if (leaving is not null)
        {
            // The button is renamed for what comes next ("Next", "Deal the next hand") before
            // focus lands on it, so only its new name is read.
            SetButton(PrimaryButton, Session.Gate.IsWaiting ? Session.ContinueControl : Session.Primary);
            FocusPrimary();
        }
        if (leaving is not null) _hand.Remove(leaving);
        for (var i = 0; i < cards.Count; i++) _hand[i].Update(cards[i]);
    }

    private void RefreshSeats()
    {
        var seats = Session.Seats;
        // The player first, then the others in play order from their chair.
        var mine = seats.ToList().FindIndex(s => s.IsMe);
        var ordered = mine < 0 ? seats.ToList() : seats.Skip(mine).Concat(seats.Take(mine)).ToList();
        if (_seats.Count != ordered.Count || _seats.Select(s => s.Seat).SequenceEqual(ordered.Select(o => o.Seat)) is false)
        {
            _seats.Clear();
            foreach (var s in ordered) _seats.Add(new SeatItem(s.Seat));
        }
        for (var i = 0; i < ordered.Count; i++) _seats[i].Update(ordered[i]);
    }

    private void RefreshControls()
    {
        var primary = Session.Gate.IsWaiting ? Session.ContinueControl : Session.Primary;
        SetButton(PrimaryButton, primary);

        var wanted = Session.Secondary;
        ControlsPanel.Visibility = wanted.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var keep = new HashSet<string>(wanted.Select(KeyOf));
        foreach (var id in _secondary.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            var gone = _secondary[id];
            // Focus moves before the control goes, never after, so it never falls to the window.
            if (gone.IsKeyboardFocusWithin) FocusPrimary();
            ControlsPanel.Children.Remove(gone);
            _secondary.Remove(id);
        }
        foreach (var c in wanted)
        {
            if (_secondary.TryGetValue(KeyOf(c), out var el)) Update(el, c);
            else _secondary[KeyOf(c)] = Create(c);
        }
        // As in the hand: in order without moving the focused control.
        var children = ControlsPanel.Children;
        var keyOf = _secondary.ToDictionary(p => (UIElement)p.Value, p => p.Key);
        var focused = _secondary.FirstOrDefault(p => p.Value.IsKeyboardFocusWithin).Key;
        ListOrder.InOrder(wanted.Select(KeyOf).ToList(), () => children.Count, i => keyOf[children[i]],
            (from, to) =>
            {
                var el = children[from];
                children.RemoveAt(from);
                children.Insert(to, el);
            },
            (i, key) => children.Insert(i, _secondary[key]), focused);
    }

    private static string KeyOf(GameControl c) => c.Kind + ":" + c.Id;

    private static void SetButton(Button b, GameControl c)
    {
        b.Content = new AccessText { Text = c.Title.Replace("_", "__") };
        AutomationProperties.SetName(b, c.Title);
        b.Tag = c.Enabled ? null : "dimmed";
        b.DataContext = c;
    }

    private FrameworkElement Create(GameControl c)
    {
        FrameworkElement el = c.Kind switch
        {
            ControlKind.Toggle => new CheckBox { VerticalAlignment = VerticalAlignment.Center },
            ControlKind.Choice => new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 8) },
            _ => new Button { Style = (Style)FindResource("SecondaryButton") },
        };
        switch (el)
        {
            case Button b:
                b.Click += (_, _) => (b.DataContext as GameControl)?.Action();
                break;
            case CheckBox box:
                // A resource reference, not a copy, so a change of theme recolours it.
                box.SetResourceReference(ForegroundProperty, "Brush.OnFelt");
                box.Click += (_, _) => (box.DataContext as GameControl)?.OnToggle?.Invoke(box.IsChecked == true);
                break;
            case StackPanel panel:
                var combo = new ComboBox { MinWidth = 120 };
                var label = new Label { Target = combo, Style = (Style)FindResource("FeltLabel"), VerticalAlignment = VerticalAlignment.Center };
                combo.SelectionChanged += (_, _) =>
                {
                    if (panel.Tag is "updating" || combo.SelectedIndex < 0) return;
                    (panel.DataContext as GameControl)?.OnSelect?.Invoke(combo.SelectedIndex);
                };
                panel.Children.Add(label);
                panel.Children.Add(combo);
                break;
        }
        Update(el, c);
        return el;
    }

    private static void Update(FrameworkElement el, GameControl c)
    {
        el.DataContext = c;
        switch (el)
        {
            case Button b:
                SetButton(b, c);
                break;
            case CheckBox box:
                box.Content = c.Title;
                box.IsChecked = c.IsChecked;
                break;
            case StackPanel { Children: [Label label, ComboBox combo] } panel:
                panel.Tag = "updating";
                label.Content = ChoiceLabel(c.Title);
                AutomationProperties.SetName(combo, c.Title);
                if (!combo.ItemsSource?.Cast<string>().SequenceEqual(c.Options) ?? true) combo.ItemsSource = c.Options.ToList();
                combo.SelectedIndex = c.SelectedIndex;
                panel.Tag = null;
                break;
        }
    }

    private static void RefreshTable(ListView list, GridView grid, ScoreTable table, ref string shape, ObservableCollection<RowItem> rows)
    {
        var newShape = string.Join("|", table.Columns);
        if (newShape != shape)
        {
            grid.Columns.Clear();
            for (var i = 0; i < table.Columns.Count; i++)
                grid.Columns.Add(new GridViewColumn { Header = table.Columns[i], DisplayMemberBinding = new Binding($"Cells[{i}]") });
            shape = newShape;
        }
        if (!ReferenceEquals(list.ItemsSource, rows)) list.ItemsSource = rows;
        Sync(rows, table.Rows.Count, (item, i) => item.Update(table.Rows[i], table.RowName(i)), list);
    }

    /// <summary>
    /// Brings a list of rows to <paramref name="count"/> items, updating the ones that stay in
    /// place. Rows are only ever added or removed at the end, and if the row that has focus is
    /// about to go, focus moves to the new last row first.
    /// </summary>
    private static void Sync(ObservableCollection<RowItem> rows, int count, Action<RowItem, int> update, ItemsControl list)
    {
        if (rows.Count > count && list.IsKeyboardFocusWithin
            && Keyboard.FocusedElement is FrameworkElement { DataContext: RowItem f } && rows.IndexOf(f) >= count)
        {
            // To the new last row, or to the list itself when none are left (it is then its own
            // Tab stop, read as empty).
            if (count > 0) (list.ItemContainerGenerator.ContainerFromIndex(count - 1) as UIElement)?.Focus();
            else list.Focus();
        }
        while (rows.Count > count) rows.RemoveAt(rows.Count - 1);
        while (rows.Count < count) rows.Add(new RowItem());
        for (var i = 0; i < count; i++) update(rows[i], i);
    }

    private void RefreshLog()
    {
        var log = Session.Log;
        if (log.Count < _log.Count)
        {
            if (LogList.IsKeyboardFocusWithin) LogList.Focus();
            _log.Clear();
        }
        var fresh = log.Count - _log.Count;
        for (var i = fresh - 1; i >= 0; i--) _log.Insert(0, new LogLine(log[i]));
    }

    // ---- focus ----

    public void FocusHand()
    {
        var item = HandList.SelectedItem as HandItem ?? _hand.FirstOrDefault();
        if (item is null)
        {
            FocusPrimary();
            return;
        }
        FocusCard(item.Id);
    }

    /// <summary>
    /// G goes to the newest line every time. Going back to the line you were last on, however old,
    /// is what Tab and the label's access key do.
    /// </summary>
    public void FocusLog()
    {
        if (LogList.Items.Count > 0) LogList.SelectedIndex = 0;
        FocusList(LogList);
    }

    private void FocusPrimary() => PrimaryButton.Focus();

    /// <summary>The first of the phase's choices: the bid amount, Order it up, Pick up the blind.</summary>
    private void FocusChoices()
    {
        ControlsPanel.UpdateLayout();
        foreach (var el in ControlsPanel.Children.OfType<FrameworkElement>())
        {
            var target = el is StackPanel { Children: [_, ComboBox combo] } ? combo : el;
            if (target.Focusable && target.IsVisible && target.Focus()) return;
        }
        FocusPrimary();
    }

    private void FocusCard(string id)
    {
        var item = _hand.FirstOrDefault(h => h.Id == id);
        if (item is null) return;
        HandList.SelectedItem = item;
        HandList.UpdateLayout();
        if (HandList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem c) c.Focus();
    }

    /// <summary>
    /// Tab goes back to the line of the log that was left. Once newer lines have pushed it out of
    /// sight it has no element, and WPF would take the first line it finds instead. That focus is
    /// turned down before it lands, so the first line is never read on the way. Only Tab is changed:
    /// a click, or a screen reader that moves focus itself, asked for that very line.
    /// </summary>
    private void LogList_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var fromInside = e.OldFocus is DependencyObject old && ItemsControl.ContainerFromElement(LogList, old) is not null;
        if (fromInside || LogList.SelectedItem is not { } left || !Keyboard.IsKeyDown(Key.Tab)) return;
        if (e.NewFocus is not ListBoxItem item || ReferenceEquals(item.DataContext, left)) return;
        FocusList(LogList);
        // If the line couldn't take focus, WPF's own choice goes ahead rather than Tab doing nothing.
        e.Handled = LogList.IsKeyboardFocusWithin;
    }

    private static void FocusList(ListBox list)
    {
        if (list.Items.Count == 0)
        {
            list.Focus();
            return;
        }
        if (list.SelectedIndex < 0) list.SelectedIndex = 0;
        // Laid out after the scroll, not before: a line out of sight has no element to take focus
        // until then, and focus went nowhere without a word.
        list.ScrollIntoView(list.SelectedItem);
        list.UpdateLayout();
        (list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) as UIElement)?.Focus();
    }

    /// <summary>
    /// A label's access key, or a click on empty space, focuses the list itself, which a screen
    /// reader reads as just "list". Move on to the current item.
    /// </summary>
    private void List_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // The selected line is the one Tab goes back to, and focus set by a screen reader selects nothing.
        if (ReferenceEquals(sender, LogList) && e.NewFocus is ListBoxItem line) line.IsSelected = true;
        if (sender is ListBox list && ReferenceEquals(e.NewFocus, list) && list.Items.Count > 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (ReferenceEquals(Keyboard.FocusedElement, list)) FocusList(list);
            });
    }

    // ---- keys ----

    private HandItem? FocusedCard =>
        Keyboard.FocusedElement is ListBoxItem { DataContext: HandItem h } && HandList.IsKeyboardFocusWithin ? h : null;

    /// <summary>
    /// The hand's keys, by position in the hand rather than by where cards fall on screen (they
    /// overlap): Left and Up the previous card, Right and Down the next, Home and End the ends.
    /// Enter or Space plays or chooses the card.
    /// </summary>
    private void HandList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || FocusedCard is not { } card) return;
        var i = _hand.IndexOf(card);
        int? to = e.Key switch
        {
            Key.Left or Key.Up => Math.Max(0, i - 1),
            Key.Right or Key.Down => Math.Min(_hand.Count - 1, i + 1),
            Key.Home => 0,
            Key.End => _hand.Count - 1,
            _ => null,
        };
        if (to is { } t)
        {
            e.Handled = true;
            if (t != i) FocusCard(_hand[t].Id);
            return;
        }
        if (e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            Session.Activate(card.Source);
        }
    }

    private void HandList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(HandList, d) is ListBoxItem { DataContext: HandItem h })
            Session.Activate(h.Source);
    }

    /// <summary>Left and Up go back round the table, Right and Down forward, in play order.</summary>
    private void TableList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || _seats.Count == 0) return;
        var step = e.Key switch { Key.Left or Key.Up => -1, Key.Right or Key.Down => 1, _ => 0 };
        if (step == 0) return;
        e.Handled = true;
        var i = Math.Clamp(Math.Max(0, TableList.SelectedIndex) + step, 0, _seats.Count - 1);
        TableList.SelectedIndex = i;
        (TableList.ItemContainerGenerator.ContainerFromIndex(i) as UIElement)?.Focus();
    }

    private void PrimaryButton_Click(object sender, RoutedEventArgs e) => (PrimaryButton.DataContext as GameControl)?.Action();

    /// <summary>
    /// The game's single keys, the same as the browser games: the review letters, N to move on,
    /// R to repeat, G for the log, 1 to 9 for a card. Not while typing in a box or choosing from
    /// a list, where letters mean what they always mean.
    /// </summary>
    private void View_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (Keyboard.FocusedElement is TextBox { IsReadOnly: false } or ComboBox or ComboBoxItem) return;

        if (e.Key is >= Key.D1 and <= Key.D9 or Key.D0 or >= Key.NumPad1 and <= Key.NumPad9 or Key.NumPad0)
        {
            var n = e.Key switch
            {
                Key.D0 or Key.NumPad0 => 10,
                >= Key.NumPad1 and <= Key.NumPad9 => e.Key - Key.NumPad1 + 1,
                _ => e.Key - Key.D1 + 1,
            };
            e.Handled = true;
            if (n <= _hand.Count) FocusCard(_hand[n - 1].Id);
            else Session.Announcer.Request(_hand.Count == 0 ? "Your hand is empty." : $"You hold {_hand.Count} cards.");
            return;
        }

        if (e.Key is < Key.A or > Key.Z) return;
        var ch = (char)('a' + (e.Key - Key.A));
        if (Session.Reviews.FirstOrDefault(r => r.Key == ch) is { } review)
        {
            e.Handled = true;
            Session.Announcer.Request(review.Text());
            return;
        }
        if (Session.Secondary.FirstOrDefault(c => c.Key == ch) is { } control)
        {
            e.Handled = true;
            control.Action();
            return;
        }
        switch (ch)
        {
            case 'n':
                e.Handled = true;
                Session.Advance();
                break;
            case 'r':
                e.Handled = true;
                Session.Announcer.RepeatLast();
                break;
            case 'g':
                e.Handled = true;
                FocusLog();
                break;
        }
    }

    private void View_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (e.Text == "?" && Keyboard.FocusedElement is not TextBox { IsReadOnly: false })
        {
            e.Handled = true;
            _window.ShowKeys();
        }
    }
}
