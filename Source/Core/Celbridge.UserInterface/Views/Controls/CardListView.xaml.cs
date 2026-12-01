using System.Collections;
using System.Collections.Specialized;
using Celbridge.UserInterface.Helpers;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace Celbridge.UserInterface.Views.Controls;

// One card in the list. Container is what the list positions and drags; Card is the expander inside it, and
// Outline is the ring drawn over the expander's own border to mark the card the pointer is carrying. The
// transform holds the card under the pointer, and the grip glyph takes the accent with the outline. A
// single-card list carries no grip, so the grip and its glyph are optional. A read-only list disables the
// body and the delete button, and dims the grip.
internal sealed record CardEntry(
    object Item,
    Grid Container,
    Expander Card,
    Border Outline,
    TranslateTransform Transform,
    ContentControl Body,
    IconButton DeleteButton,
    FrameworkElement? Grip,
    Icon? GripIcon);

// What a reorder drag carries from the grab to the drop. The pitch and grab offset are measured once, at
// the grab, and never re-read from the rows.
internal sealed class CardDragState
{
    public required CardEntry Entry { get; init; }

    public required Pointer Pointer { get; init; }

    public required int OriginalIndex { get; init; }

    public required double GrabOffset { get; init; }

    public required double RowPitch { get; init; }

    public int SlotIndex { get; set; }
}

/// <summary>
/// Editor for a setting that is a list of records: one expander card per entry, with add, delete and
/// drag-to-reorder controls. The cards are the source of truth for the setting they edit, the way form
/// inputs are for a setting that is a single value. The consumer supplies the collapsed header, the
/// expanded body and any extra header actions as templates, and the list it edits as ItemsSource.
/// A reorder never takes a card out of the visual tree, so a body template may hold controls whose state
/// would not survive that, such as a picker.
/// </summary>
public sealed partial class CardListView : UserControl
{
    // The automation ID of every card's expander. The automation tools find a card by this ID.
    private const string CardAutomationId = "CardListCard";

    private readonly List<CardEntry> _cards = new();
    private readonly IStringLocalizer _stringLocalizer;

    private CardDragState? _dragState;

    // The card the keyboard is on, which the reorder keys move.
    private CardEntry? _focusedEntry;

    // Set while the drop writes the new order back, so the collection change it raises does not rebuild
    // the cards out from under the drag that just placed them.
    private bool _isCommittingOrder;

    // Set while the add button's request is being handled, so the entry the consumer adds in response opens
    // ready to fill in. Populating a list raises the same collection change and must leave every card shut.
    private bool _isHandlingAddRequest;

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource),
        typeof(IList),
        typeof(CardListView),
        new PropertyMetadata(null, OnItemsSourceChanged));

    public static readonly DependencyProperty HeaderTemplateProperty = DependencyProperty.Register(
        nameof(HeaderTemplate),
        typeof(DataTemplate),
        typeof(CardListView),
        new PropertyMetadata(null, OnTemplateChanged));

    public static readonly DependencyProperty BodyTemplateProperty = DependencyProperty.Register(
        nameof(BodyTemplate),
        typeof(DataTemplate),
        typeof(CardListView),
        new PropertyMetadata(null, OnTemplateChanged));

    public static readonly DependencyProperty HeaderActionsTemplateProperty = DependencyProperty.Register(
        nameof(HeaderActionsTemplate),
        typeof(DataTemplate),
        typeof(CardListView),
        new PropertyMetadata(null, OnTemplateChanged));

    public static readonly DependencyProperty AddButtonTextProperty = DependencyProperty.Register(
        nameof(AddButtonText),
        typeof(string),
        typeof(CardListView),
        new PropertyMetadata(string.Empty, OnAddButtonTextChanged));

    public static readonly DependencyProperty AddRowContentProperty = DependencyProperty.Register(
        nameof(AddRowContent),
        typeof(object),
        typeof(CardListView),
        new PropertyMetadata(null, OnAddRowContentChanged));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText),
        typeof(string),
        typeof(CardListView),
        new PropertyMetadata(string.Empty, OnEmptyTextChanged));

    public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register(
        nameof(IsReadOnly),
        typeof(bool),
        typeof(CardListView),
        new PropertyMetadata(false, OnIsReadOnlyChanged));

    public static readonly DependencyProperty CardNamePathProperty = DependencyProperty.Register(
        nameof(CardNamePath),
        typeof(string),
        typeof(CardListView),
        new PropertyMetadata(string.Empty, OnTemplateChanged));

    /// <summary>
    /// The list the cards edit. Delete and reorder write straight to it, so it must be mutable; supply an
    /// ObservableCollection for the cards to follow additions the consumer makes.
    /// </summary>
    public IList? ItemsSource
    {
        get => (IList?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>
    /// The content of a card's collapsed header, which identifies the entry.
    /// </summary>
    public DataTemplate? HeaderTemplate
    {
        get => (DataTemplate?)GetValue(HeaderTemplateProperty);
        set => SetValue(HeaderTemplateProperty, value);
    }

    /// <summary>
    /// The content a card reveals when it is expanded, which edits the entry.
    /// </summary>
    public DataTemplate? BodyTemplate
    {
        get => (DataTemplate?)GetValue(BodyTemplateProperty);
        set => SetValue(BodyTemplateProperty, value);
    }

    /// <summary>
    /// Extra controls placed in the header ahead of the delete button, for actions that should be reachable
    /// without expanding the card.
    /// </summary>
    public DataTemplate? HeaderActionsTemplate
    {
        get => (DataTemplate?)GetValue(HeaderActionsTemplateProperty);
        set => SetValue(HeaderActionsTemplateProperty, value);
    }

    /// <summary>
    /// The label of the button that asks for a new entry.
    /// </summary>
    public string AddButtonText
    {
        get => (string)GetValue(AddButtonTextProperty);
        set => SetValue(AddButtonTextProperty, value);
    }

    /// <summary>
    /// Extra controls placed in the add row, ahead of the button that asks for a new entry, for actions
    /// that add an entry some other way.
    /// </summary>
    public object? AddRowContent
    {
        get => GetValue(AddRowContentProperty);
        set => SetValue(AddRowContentProperty, value);
    }

    /// <summary>
    /// The message shown in place of the cards while the list is empty.
    /// </summary>
    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    /// <summary>
    /// Returns true when the list only shows its entries. The cards still expand, and the header actions stay
    /// enabled. The add row, each card's body and delete button are disabled, and the cards cannot be reordered.
    /// </summary>
    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>
    /// Returns the path of the item property that names each card. A screen reader announces the card by this name.
    /// A new value of the property renames the card.
    /// </summary>
    public string CardNamePath
    {
        get => (string)GetValue(CardNamePathProperty);
        set => SetValue(CardNamePathProperty, value);
    }

    /// <summary>
    /// Raised when the user asks for a new entry. Only the consumer knows what a blank entry is, so it adds
    /// the item to ItemsSource itself.
    /// </summary>
    public event EventHandler? AddRequested;

    // The shared icon scale, read from the application resources so the cards carry the same glyph size as
    // the rest of the chrome.
    private static double IconSize => (double)Application.Current.Resources[XamlResourceKeys.IconSizeMedium];

    public CardListView()
    {
        _stringLocalizer = ServiceLocator.AcquireService<IStringLocalizer>();

        InitializeComponent();

        LayoutRoot.PointerMoved += LayoutRoot_PointerMoved;
        LayoutRoot.PointerReleased += LayoutRoot_PointerReleased;
        LayoutRoot.PointerCaptureLost += LayoutRoot_PointerCaptureLost;

        ActualThemeChanged += CardListView_ActualThemeChanged;
    }

    // A card's outline and grip take the new theme's accent.
    private void CardListView_ActualThemeChanged(FrameworkElement sender, object args)
    {
        foreach (var entry in _cards)
        {
            UpdateCardAppearance(entry);
        }
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var cardListView = (CardListView)d;

        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= cardListView.ItemsSource_CollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection)
        {
            newCollection.CollectionChanged += cardListView.ItemsSource_CollectionChanged;
        }

        cardListView.RebuildCards();
    }

    private static void OnTemplateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var cardListView = (CardListView)d;
        cardListView.RebuildCards();
    }

    private static void OnAddButtonTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var cardListView = (CardListView)d;
        cardListView.AddButton.Content = cardListView.AddButtonText;
    }

    private static void OnAddRowContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var cardListView = (CardListView)d;
        cardListView.AddRowContentControl.Content = cardListView.AddRowContent;
    }

    private static void OnEmptyTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var cardListView = (CardListView)d;
        cardListView.EmptyTextBlock.Text = cardListView.EmptyText;
    }

    private static void OnIsReadOnlyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var cardListView = (CardListView)d;
        cardListView.CancelDrag();
        cardListView.ApplyReadOnly();
    }

    private void ApplyReadOnly()
    {
        var isEditable = !IsReadOnly;

        AddButton.IsEnabled = isEditable;
        AddRowContentControl.IsEnabled = isEditable;

        foreach (var entry in _cards)
        {
            ApplyReadOnly(entry);
        }
    }

    private void ApplyReadOnly(CardEntry entry)
    {
        var isEditable = !IsReadOnly;

        entry.Body.IsEnabled = isEditable;
        entry.DeleteButton.IsEnabled = isEditable;

        if (entry.Grip is not null)
        {
            // A grip is a glyph with no disabled look, so a read-only list dims it.
            entry.Grip.Opacity = isEditable ? 1 : Opacities.Dimmed;
        }
    }

    private void ItemsSource_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isCommittingOrder)
        {
            return;
        }

        RebuildCards();

        // An entry the user just asked for opens ready to fill in, which the rebuild would otherwise leave
        // closed like the rest. A list being populated adds entries the same way and stays shut.
        if (_isHandlingAddRequest
            && e.Action == NotifyCollectionChangedAction.Add
            && e.NewStartingIndex >= 0
            && e.NewStartingIndex < _cards.Count)
        {
            _cards[e.NewStartingIndex].Card.IsExpanded = true;
        }
    }

    private void RebuildCards()
    {
        CancelDrag();

        _focusedEntry = null;

        _cards.Clear();
        CardsPanel.Children.Clear();
        CardsPanel.RowDefinitions.Clear();

        var items = ItemsSource;
        if (items is not null)
        {
            foreach (var item in items)
            {
                if (item is null)
                {
                    continue;
                }

                var entry = CreateCard(item, items.Count);
                _cards.Add(entry);

                CardsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                CardsPanel.Children.Add(entry.Container);
            }

            ApplyCardRows();
        }

        EmptyTextBlock.Visibility = _cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private CardEntry CreateCard(object item, int itemCount)
    {
        var transform = new TranslateTransform();

        var headerGrid = new Grid
        {
            ColumnSpacing = 8
        };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Disabling the body disables every control inside it.
        var body = new ContentControl
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            IsTabStop = false,
            Content = item,
            ContentTemplate = BodyTemplate
        };

        var card = new Expander
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Header = headerGrid,
            Content = body
        };

        AutomationProperties.SetAutomationId(card, CardAutomationId);

        if (!string.IsNullOrEmpty(CardNamePath))
        {
            card.SetBinding(AutomationProperties.NameProperty, new Binding
            {
                Source = item,
                Path = new PropertyPath(CardNamePath),
                Mode = BindingMode.OneWay
            });
        }

        card.KeyDown += Card_KeyDown;
        card.GotFocus += Card_GotFocus;
        card.LostFocus += Card_LostFocus;

        // A single card has nothing to reorder against, so it carries no grip.
        FrameworkElement? grip = null;
        Icon? gripIcon = null;
        if (itemCount > 1)
        {
            gripIcon = new Icon
            {
                IconName = "bs-grip-vertical",
                FontSize = IconSize
            };

            grip = CreateGrip(card, gripIcon);
            Grid.SetColumn(grip, 0);
            headerGrid.Children.Add(grip);
        }

        var headerContent = new ContentPresenter
        {
            Content = item,
            ContentTemplate = HeaderTemplate,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(headerContent, 1);
        headerGrid.Children.Add(headerContent);

        var deleteButton = CreateDeleteButton(item, card);

        var actions = CreateHeaderActions(item, deleteButton);
        Grid.SetColumn(actions, 2);
        headerGrid.Children.Add(actions);

        // Every visual state of the stock header animates its border, and an animated value cannot be
        // overridden, so the held card is marked with a ring drawn over that border rather than by changing
        // it. Same bounds and corners, so it reads as the border taking the accent.
        var outline = new Border
        {
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false
        };

        var container = new Grid
        {
            RenderTransform = transform
        };
        container.Children.Add(card);
        container.Children.Add(outline);

        var entry = new CardEntry(item, container, card, outline, transform, body, deleteButton, grip, gripIcon);

        ApplyReadOnly(entry);

        return entry;
    }

    private FrameworkElement CreateGrip(Expander card, Icon gripIcon)
    {
        var grip = new Border
        {
            Padding = new Thickness(2, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Tag = card,
            Child = gripIcon
        };

        var reorderText = _stringLocalizer.GetString("CardList_Reorder").Value;
        ToolTipService.SetToolTip(grip, reorderText);
        AutomationProperties.SetName(grip, reorderText);

        grip.PointerPressed += Grip_PointerPressed;

        return grip;
    }

    private StackPanel CreateHeaderActions(object item, IconButton deleteButton)
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (HeaderActionsTemplate is not null)
        {
            actions.Children.Add(new ContentPresenter
            {
                Content = item,
                ContentTemplate = HeaderActionsTemplate,
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        actions.Children.Add(deleteButton);

        // The header sits inside the expander's own toggle. Marking a press on one of these controls handled
        // keeps the press from opening the card.
        actions.PointerPressed += Actions_PointerHandled;
        actions.PointerReleased += Actions_PointerHandled;

        return actions;
    }

    private IconButton CreateDeleteButton(object item, Expander card)
    {
        // Delete shows only while the card is open, so a collapsed list carries no destructive control and
        // an entry cannot be removed without its contents having been on screen first.
        var deleteButton = new IconButton
        {
            VerticalAlignment = VerticalAlignment.Center,
            Tag = item,
            Visibility = card.IsExpanded ? Visibility.Visible : Visibility.Collapsed,
            Content = new Icon
            {
                Symbol = IconSymbol.Delete,
                FontSize = IconSize
            }
        };

        var deleteText = _stringLocalizer.GetString("CardList_Delete").Value;
        ToolTipService.SetToolTip(deleteButton, deleteText);
        AutomationProperties.SetName(deleteButton, deleteText);

        deleteButton.Click += DeleteButton_Click;

        card.Expanding += (sender, args) => deleteButton.Visibility = Visibility.Visible;
        card.Collapsed += (sender, args) => deleteButton.Visibility = Visibility.Collapsed;

        return deleteButton;
    }

    private void Actions_PointerHandled(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        _isHandlingAddRequest = true;
        try
        {
            AddRequested?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _isHandlingAddRequest = false;
        }
    }

    /// <summary>
    /// Opens the card for an entry and brings it into view. Does nothing when the entry has no card.
    /// </summary>
    public void ExpandCard(object item)
    {
        var entry = _cards.FirstOrDefault(candidate => ReferenceEquals(candidate.Item, item));
        if (entry is null)
        {
            return;
        }

        entry.Card.IsExpanded = true;

        // A card that has just been added, or one in a list that has just been shown, has no position to
        // scroll to until the layout it is part of has run.
        DispatcherQueue.TryEnqueue(() => entry.Container.StartBringIntoView());
    }

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        var deleteButton = (FrameworkElement)sender;
        var item = deleteButton.Tag;

        var items = ItemsSource;
        if (items is null
            || item is null)
        {
            return;
        }

        var index = IndexOfItem(items, item);
        if (index < 0)
        {
            return;
        }

        items.RemoveAt(index);
    }

    private void Grip_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;

        if (IsReadOnly
            || _dragState is not null
            || _cards.Count < 2)
        {
            return;
        }

        var grip = (FrameworkElement)sender;
        var card = (Expander)grip.Tag;

        var entry = _cards.FirstOrDefault(candidate => candidate.Card == card);
        if (entry is null)
        {
            return;
        }

        // A press marks its card, so one that only collapses the list still shows which card it found.
        card.Focus(FocusState.Pointer);

        // A drag runs against a collapsed list, because uniform rows are what the placement arithmetic
        // needs. Collapsing as part of the grab would shorten everything above the grabbed row and slide it
        // out from under the pointer, so the first press on a grip while anything is open only tidies the
        // list; the user presses again to drag.
        if (CollapseExpandedCards())
        {
            return;
        }

        var originalIndex = _cards.IndexOf(entry);
        var cardTops = _cards.Select(candidate => TopInLayoutRoot(candidate.Container)).ToList();
        var pointerY = e.GetCurrentPoint(LayoutRoot).Position.Y;

        // Measured between two rows rather than from one row's height, so it takes in the spacing between
        // the cards as well.
        var rowPitch = cardTops[1] - cardTops[0];

        if (!LayoutRoot.CapturePointer(e.Pointer))
        {
            return;
        }

        _dragState = new CardDragState
        {
            Entry = entry,
            Pointer = e.Pointer,
            OriginalIndex = originalIndex,
            GrabOffset = pointerY - cardTops[originalIndex],
            RowPitch = rowPitch,
            SlotIndex = originalIndex
        };

        UpdateCardAppearance(entry);
    }

    // Derives a card's marking from the state it is in, so a card that stops being held falls back to the
    // selection marking rather than to none.
    private void UpdateCardAppearance(CardEntry entry)
    {
        var isHeld = _dragState is not null
            && ReferenceEquals(_dragState.Entry, entry);

        var isFocused = ReferenceEquals(_focusedEntry, entry);

        Canvas.SetZIndex(entry.Container, isHeld ? 1 : 0);

        if (isHeld
            || isFocused)
        {
            // Read now rather than at build time, the expander taking its corners from a style that is
            // resolved once the card is in the tree.
            entry.Outline.CornerRadius = entry.Card.CornerRadius;

            entry.Outline.BorderBrush = DesignTokenBrushes.Get(this, XamlResourceKeys.AccentBrush);
        }
        else
        {
            entry.Outline.ClearValue(Border.BorderBrushProperty);
        }

        if (entry.GripIcon is null)
        {
            return;
        }

        if (isHeld)
        {
            entry.GripIcon.Foreground = DesignTokenBrushes.Get(this, XamlResourceKeys.AccentContrastBrush);
            return;
        }

        entry.GripIcon.ClearValue(IconElement.ForegroundProperty);
    }

    // Tracks which card the keyboard is on. Focus reaching a card body raises this too, which is what marks
    // the card an expanded list's reorder keys act on.
    private void Card_GotFocus(object sender, RoutedEventArgs e)
    {
        var card = (Expander)sender;

        var entry = _cards.FirstOrDefault(candidate => candidate.Card == card);
        if (entry is null
            || ReferenceEquals(_focusedEntry, entry))
        {
            return;
        }

        var previousEntry = _focusedEntry;
        _focusedEntry = entry;

        if (previousEntry is not null)
        {
            UpdateCardAppearance(previousEntry);
        }

        UpdateCardAppearance(entry);
    }

    private void Card_LostFocus(object sender, RoutedEventArgs e)
    {
        var card = (Expander)sender;

        if (_focusedEntry is null
            || _focusedEntry.Card != card)
        {
            return;
        }

        var entry = _focusedEntry;
        _focusedEntry = null;

        UpdateCardAppearance(entry);
    }

    // Collapses every open card, reporting whether any was open.
    private bool CollapseExpandedCards()
    {
        var wasAnyExpanded = false;

        foreach (var entry in _cards)
        {
            if (!entry.Card.IsExpanded)
            {
                continue;
            }

            entry.Card.IsExpanded = false;
            wasAnyExpanded = true;
        }

        return wasAnyExpanded;
    }

    private void LayoutRoot_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        // Only the pointer that took hold of the grip drives the placement, so a second one arriving
        // mid-drag cannot take the card over.
        if (_dragState is null
            || e.Pointer.PointerId != _dragState.Pointer.PointerId)
        {
            return;
        }

        e.Handled = true;

        var measurements = new CardReorderMeasurements(
            PointerY: e.GetCurrentPoint(LayoutRoot).Position.Y,
            GrabOffset: _dragState.GrabOffset,
            // Read live: the panel's own position is unaffected by the rows reordering inside it, but it
            // does follow the settings surface scrolling under the drag.
            ListTop: TopInLayoutRoot(CardsPanel),
            RowPitch: _dragState.RowPitch,
            RowCount: _cards.Count);

        var placement = CardReorder.PlacementForPointer(measurements);
        if (placement is null)
        {
            return;
        }

        ApplySlot(placement.SlotIndex);

        // A render transform does not affect layout, so holding the card away from its slot neither moves
        // the rows around it nor feeds back into the next placement.
        _dragState.Entry.Transform.Y = placement.Offset;
    }

    private void LayoutRoot_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragState is null
            || e.Pointer.PointerId != _dragState.Pointer.PointerId)
        {
            return;
        }

        e.Handled = true;

        // Recorded before the capture is released, which raises PointerCaptureLost synchronously.
        var pointer = _dragState.Pointer;
        CompleteDrag();

        LayoutRoot.ReleasePointerCapture(pointer);
    }

    private void LayoutRoot_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        // The pointer was taken over mid-drag. The cards are already in the arrangement the last move
        // placed them in, so that arrangement is what gets recorded.
        CompleteDrag();
    }

    // Moves the dragged card into a slot. The other cards hold their relative order for the whole drag, so
    // placing the card at the target index always produces the same arrangement, whatever the list
    // currently looks like. That makes reapplying a slot a no-op and leaves no incremental state to drift.
    private void ApplySlot(int slotIndex)
    {
        if (_dragState is null
            || slotIndex == _dragState.SlotIndex)
        {
            return;
        }

        _dragState.SlotIndex = slotIndex;

        var entry = _dragState.Entry;

        _cards.Remove(entry);
        _cards.Insert(slotIndex, entry);

        ApplyCardRows();
    }

    // Positions each card by its place in the list. Assigning rows keeps every card in the tree: one taken
    // out and put back loses the state its controls hold, such as a picker's selection.
    private void ApplyCardRows()
    {
        for (var index = 0; index < _cards.Count; index++)
        {
            Grid.SetRow(_cards[index].Container, index);
        }
    }

    private void CompleteDrag()
    {
        if (_dragState is null)
        {
            return;
        }

        var dragState = _dragState;
        _dragState = null;

        dragState.Entry.Transform.Y = 0;
        UpdateCardAppearance(dragState.Entry);

        if (dragState.SlotIndex == dragState.OriginalIndex)
        {
            return;
        }

        CommitCardOrder(dragState.Entry.Item, dragState.SlotIndex);
    }

    // Moves a card one slot with the keyboard, which is how the list reorders without a pointer. The card
    // keeps focus because nothing leaves the tree, so a run of presses walks it through the list.
    private void Card_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Up
            && e.Key != VirtualKey.Down)
        {
            return;
        }

        if (IsReadOnly
            || !EditKeyboard.IsAltDown())
        {
            return;
        }

        e.Handled = true;

        var card = (Expander)sender;

        var entry = _cards.FirstOrDefault(candidate => candidate.Card == card);
        if (entry is null)
        {
            return;
        }

        // A reorder runs against a collapsed list, the way a drag does, so the first press only tidies the
        // list and the user presses again to move the card. Collapsing and moving at once would shift the
        // list under the card the user is watching.
        if (CollapseExpandedCards())
        {
            // Collapsing takes a card body out of the tree, and the keyboard with it when focus was in
            // there, so the card takes focus back and the second press reaches the same one.
            card.Focus(FocusState.Keyboard);
            return;
        }

        var currentIndex = _cards.IndexOf(entry);
        var targetIndex = e.Key == VirtualKey.Up ? currentIndex - 1 : currentIndex + 1;

        if (targetIndex < 0
            || targetIndex >= _cards.Count)
        {
            return;
        }

        _cards.Remove(entry);
        _cards.Insert(targetIndex, entry);

        ApplyCardRows();

        CommitCardOrder(entry.Item, targetIndex);
    }

    // Brings the edited list into line with the cards, which already sit in the new order. The collection
    // change it raises is suppressed, so the cards are not rebuilt out from under the move that placed them.
    private void CommitCardOrder(object item, int slotIndex)
    {
        var items = ItemsSource;
        if (items is null)
        {
            return;
        }

        var index = IndexOfItem(items, item);
        if (index < 0)
        {
            return;
        }

        _isCommittingOrder = true;
        try
        {
            items.RemoveAt(index);
            items.Insert(slotIndex, item);
        }
        finally
        {
            _isCommittingOrder = false;
        }
    }

    // Abandons a drag without recording it, for a rebuild that is about to discard the cards it is holding.
    private void CancelDrag()
    {
        if (_dragState is null)
        {
            return;
        }

        var dragState = _dragState;

        // Cleared before the capture is released, so the PointerCaptureLost that raises finds no drag to
        // record rather than committing the one being abandoned.
        _dragState = null;
        dragState.Entry.Transform.Y = 0;
        UpdateCardAppearance(dragState.Entry);

        LayoutRoot.ReleasePointerCapture(dragState.Pointer);
    }

    private double TopInLayoutRoot(UIElement element)
    {
        var transform = element.TransformToVisual(LayoutRoot);

        return transform.TransformPoint(new Point(0, 0)).Y;
    }

    // The position of an entry, found by identity rather than by value. A list of records can hold two
    // equal entries, and IList.Remove would take the first of them rather than the one the user acted on.
    private static int IndexOfItem(IList items, object item)
    {
        for (var index = 0; index < items.Count; index++)
        {
            if (ReferenceEquals(items[index], item))
            {
                return index;
            }
        }

        return -1;
    }
}
