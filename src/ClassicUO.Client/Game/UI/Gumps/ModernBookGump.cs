// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Input;
using ClassicUO.Network;
using ClassicUO.Renderer;
using ClassicUO.Resources;
using ClassicUO.Utility;
using Microsoft.Xna.Framework;
using SDL3;
using System;
using System.Text;

namespace ClassicUO.Game.UI.Gumps
{
    internal class ModernBookGump : Gump
    {
        private readonly BookPages _pages;
        private readonly BookEditor _editor;
        private GumpPic _forwardGumpPic, _backwardGumpPic;
        private StbTextBox _titleTextBox, _authorTextBox;
        private string _title, _author;
        private bool _headerDirty, _updating, _conflict;
        private uint _editedAt;
        private bool _oldPacket;
        private const int LEFT_X = 38, RIGHT_X = 223, TOP = 26, HEIGHT = 180;

        public ModernBookGump(World world, uint serial, ushort count, string title, string author,
            bool editable, bool oldPacket) : base(world, serial, 0)
        {
            CanMove = true;
            AcceptMouseInput = true;
            IsEditable = editable;
            _oldPacket = oldPacket;
            _title = title;
            _author = author;
            _pages = new BookPages(count, GlyphWidth);
            _editor = new BookEditor(this);
            BuildGump(title, author);
        }

        internal int BookPageCount => _pages.Count;
        public static bool IsNewBook => Client.Game.UO.Version > ClientVersion.CV_200;
        private static byte DefaultFont => (byte)(IsNewBook ? 1 : 4);
        private int MaxPage => BookPageCount / 2 + 1;
        private int LeftPage => (ActivePage - 1) * 2 - 1;
        private bool Writable => IsEditable && !_conflict && !_pages.Conflict;
        private static int GlyphWidth(char c) => IsNewBook
            ? Client.Game.UO.FileManager.Fonts.GetCharWidthUnicode(DefaultFont, c)
            : Client.Game.UO.FileManager.Fonts.GetCharWidthASCII(DefaultFont, c);

        private void Notify(string message) =>
            World.MessageManager.HandleMessage(null, message, "System", 0, MessageType.Regular, 3, TextType.SYSTEM);

        public void Receive(int page, string[] lines) => _pages.Receive(page, lines);

        public void RefreshPages()
        {
            _pages.Refresh();
            if (_pages.Conflict && !_conflict)
            {
                Freeze();
            }
        }

        private void Freeze()
        {
            _conflict = true;
            _titleTextBox.IsEditable = _authorTextBox.IsEditable = false;
            Notify("Book changed on the server. Copy your edits before closing and reopening.");
        }

        public void RefreshHeader(int count, string title, string author, bool editable, bool oldPacket)
        {
            IsEditable = editable;
            _pages.BeginRefresh();
            if (count != BookPageCount || (_headerDirty && (title != _title || author != _author))
                || (!editable && (_pages.Dirty || _headerDirty)))
            {
                Freeze();
                return;
            }

            _oldPacket = oldPacket;
            _titleTextBox.IsEditable = _authorTextBox.IsEditable = Writable;
            if (!_headerDirty)
            {
                _updating = true;
                if (title != _title)
                {
                    _titleTextBox.SetText(_title = title);
                }
                if (author != _author)
                {
                    _authorTextBox.SetText(_author = author);
                }
                _updating = false;
            }
        }

        private void BuildGump(string title, string author)
        {
            CanCloseWithRightClick = true;

            Add
            (
                new GumpPic(0, 0, 0x1FE, 0)
                {
                    CanMove = true
                }
            );

            Add(_backwardGumpPic = new GumpPic(0, 0, 0x1FF, 0));

            Add(_forwardGumpPic = new GumpPic(356, 0, 0x200, 0));

            _forwardGumpPic.MouseUp += (sender, e) =>
            {
                if (e.Button == MouseButtonType.Left)
                {
                    SetActivePage(ActivePage + 1);
                }
            };

            _forwardGumpPic.MouseDoubleClick += (sender, e) =>
            {
                if (e.Button == MouseButtonType.Left)
                {
                    SetActivePage(MaxPage);
                }
            };

            _backwardGumpPic.MouseUp += (sender, e) =>
            {
                if (e.Button == MouseButtonType.Left)
                {
                    SetActivePage(ActivePage - 1);
                }
            };

            _backwardGumpPic.MouseDoubleClick += (sender, e) =>
            {
                if (e.Button == MouseButtonType.Left)
                {
                    SetActivePage(1);
                }
            };

            Add
            (
                _titleTextBox = new HeaderBox(this, 60)
                {
                    X = 40,
                    Y = 60,
                    Height = 25 * 2,
                    Width = 155,
                    IsEditable = IsEditable
                },
                1
            );

            _titleTextBox.SetText(title);
            _titleTextBox.TextChanged += PageZero_TextChanged;
            Add(new Label(ResGumps.By, true, 1) { X = 40, Y = 130 }, 1);

            Add
            (
                _authorTextBox = new HeaderBox(this, 30)
                {
                    X = 40,
                    Y = 160,
                    Height = 25,
                    Width = 155,
                    IsEditable = IsEditable
                },
                1
            );

            _authorTextBox.SetText(author);
            _authorTextBox.TextChanged += PageZero_TextChanged;

            for (int k = 1, x = 38; k <= BookPageCount; k++)
            {
                if (k % 2 == 1)
                {
                    x = 223; //right hand page
                }
                else
                {
                    x = 38;
                }

                int page = k + 1;

                if (page % 2 == 1)
                {
                    page += 1;
                }

                page >>= 1;
                Add(new Label(k.ToString(), true, 1) { X = x + 80, Y = 220 }, page);
            }

            ActivePage = 1;
            UpdatePageButtonVisibility();

            Client.Game.Audio.PlaySound(0x0055);
        }

        private void PageZero_TextChanged(object sender, EventArgs e)
        {
            if (!_updating)
            {
                _headerDirty = _titleTextBox.Text != _title || _authorTextBox.Text != _author;
                _editedAt = Time.Ticks;
            }
        }

        private void UpdatePageButtonVisibility()
        {
            _backwardGumpPic.IsVisible = ActivePage > 1;
            _forwardGumpPic.IsVisible = ActivePage < MaxPage;
        }

        private void SetActivePage(int page, bool followCaret = false)
        {
            page = Math.Clamp(page, 1, MaxPage);
            if (page == ActivePage)
            {
                return;
            }

            Flush();
            ActivePage = page;
            UpdatePageButtonVisibility();
            Client.Game.Audio.PlaySound(0x0055);
            if (!followCaret && _editor.HasKeyboardFocus)
            {
                _pages.Document?.Place(Math.Max(0, LeftPage) * _pages.Lines, 0, false);
            }
            if (_titleTextBox.HasKeyboardFocus || _authorTextBox.HasKeyboardFocus)
            {
                UIManager.SystemChat?.TextBoxControl?.SetKeyboardFocus();
            }

            for (int i = Math.Max(0, LeftPage); i <= LeftPage + 1 && i < BookPageCount; i++)
            {
                if (!_pages.Known(i))
                {
                    NetClient.Socket.Send_BookPageDataRequest(LocalSerial, (ushort)(i + 1));
                }
            }
        }

        public override void Update()
        {
            base.Update();
            if (!IsDisposed && Writable && (_headerDirty || _pages.Dirty) && Time.Ticks - _editedAt >= 1500)
            {
                _editedAt = Time.Ticks;
                Flush();
            }
        }

        private void Flush()
        {
            if (!Writable || !World.InGame || !NetClient.Socket.IsConnected)
            {
                return;
            }
            if (_headerDirty)
            {
                string title = _titleTextBox.Text, author = _authorTextBox.Text;
                if (FitsHeader(title, 60, _oldPacket) && FitsHeader(author, 30, _oldPacket))
                {
                    bool queued = _oldPacket
                        ? NetClient.Socket.Send_BookHeaderChanged_Old(LocalSerial, title, author)
                        : NetClient.Socket.Send_BookHeaderChanged(LocalSerial, title, author);
                    if (!queued)
                    {
                        return;
                    }
                    _title = title;
                    _author = author;
                    _headerDirty = false;
                }
            }
            if (_pages.Dirty)
            {
                _pages.Flush((number, rows) => NetClient.Socket.Send_BookPageData(LocalSerial, rows, number));
            }
        }

        internal static bool FitsHeader(string value, int limit, bool legacy) =>
            legacy ? value.Length <= limit && value.AsSpan().IndexOfAnyExceptInRange(' ', '~') < 0
                : Encoding.UTF8.GetByteCount(value) <= limit;

        private sealed class HeaderBox : StbTextBox
        {
            private readonly ModernBookGump _book;
            private readonly int _limit;

            public HeaderBox(ModernBookGump book, int limit) : base(DefaultFont, -1, 150, IsNewBook)
            {
                _book = book;
                _limit = limit;
            }

            protected override void OnTextInput(string value)
            {
                if (string.IsNullOrEmpty(value) || !IsEditable)
                {
                    return;
                }
                int start = Math.Min(SelectionStart, SelectionEnd);
                int end = Math.Max(SelectionStart, SelectionEnd);
                if (start == end)
                {
                    start = end = CaretIndex;
                }
                if (!FitsHeader(string.Concat(Text.AsSpan(0, start), value, Text.AsSpan(end)), _limit, _book._oldPacket))
                {
                    _book.Notify("The title or author exceeds the book's encoding limit.");
                    return;
                }
                base.OnTextInput(value);
            }
        }

        protected override void CloseWithRightClick()
        {
            Flush();
            if (Writable && (_headerDirty || _pages.Dirty))
            {
                Notify("Book changes could not be sent. Copy your text before closing.");
                _conflict = true;
                _titleTextBox.IsEditable = _authorTextBox.IsEditable = false;
                return;
            }
            base.CloseWithRightClick();
        }

        public override void Dispose()
        {
            if (!IsDisposed)
            {
                if (World.InGame && World.Player != null && (_headerDirty || _pages.Dirty))
                {
                    Flush();
                }
                _editor.Dispose();
                base.Dispose();
            }
        }

        public override void OnHitTestSuccess(int x, int y, ref Control res)
        {
            int page = PageAt(x - X);
            if (!IsDisposed && page >= 0 && page < BookPageCount && y >= Y + TOP && y < Y + TOP + HEIGHT)
            {
                res = _editor;
            }
        }

        private int PageAt(int x) =>
            x >= LEFT_X && x < LEFT_X + BookDocument.Width ? LeftPage :
            x >= RIGHT_X && x < RIGHT_X + BookDocument.Width ? LeftPage + 1 : -1;

        public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
        {
            base.AddToRenderLists(renderLists, x, y, ref layerDepthRef);
            float depth = layerDepthRef;
            renderLists.AddGumpNoAtlas(batcher =>
            {
                if (!IsDisposed)
                {
                    _editor.DrawPage(batcher, LeftPage, x + LEFT_X, y + TOP, depth);
                    _editor.DrawPage(batcher, LeftPage + 1, x + RIGHT_X, y + TOP, depth);
                }
                return true;
            });
            return true;
        }

        private sealed class BookEditor : Control
        {
            private readonly ModernBookGump _book;
            private readonly RenderedText[] _visible = new RenderedText[2 * BookPages.MaxRows];
            private bool _drag;
            private BookDocument Doc => _book._pages.Document;
            private int Lines => _book._pages.Lines;

            public BookEditor(ModernBookGump book)
            {
                _book = book;
                AcceptKeyboardInput = true;
                Priority = ClickPriority.High;
            }

            private void Follow()
            {
                _book.SetActivePage((Doc.CurrentRow / Lines + 1) / 2 + 1, true);
            }

            private void PointAt(int x, int y, bool extend)
            {
                int page = _book.PageAt(x - _book.X);
                if (page < 0 || page >= _book.BookPageCount || Doc == null)
                {
                    return;
                }
                int row = Math.Clamp((y - _book.Y - TOP) * Lines / HEIGHT, 0, Lines - 1);
                Doc.Place(page * Lines + row, x - _book.X - (page % 2 == 0 ? RIGHT_X : LEFT_X), extend);
            }

            protected override void OnMouseDown(int x, int y, MouseButtonType button)
            {
                if (button != MouseButtonType.Left)
                {
                    return;
                }
                SetKeyboardFocus();
                if (Doc == null)
                {
                    if (_book.IsEditable)
                    {
                        _book.Notify("Read-only layout. Use Ctrl+C to copy the loaded pages.");
                    }
                    return;
                }
                _drag = true;
                PointAt(x, y, Keyboard.Shift);
            }

            protected override bool OnMouseDoubleClick(int x, int y, MouseButtonType button)
            {
                if (button != MouseButtonType.Left || Doc == null)
                {
                    return false;
                }
                PointAt(x, y, false);
                int start = Doc.Cursor, end = start;
                while (start > 0 && !char.IsWhiteSpace(Doc.Text[start - 1]))
                {
                    start--;
                }
                while (end < Doc.Text.Length && !char.IsWhiteSpace(Doc.Text[end]))
                {
                    end++;
                }
                Doc.Move(start, false);
                Doc.Move(end, true);
                _drag = false;
                return true;
            }

            protected override void OnMouseOver(int x, int y)
            {
                if (_drag)
                {
                    PointAt(x, y, true);
                }
            }

            protected override void OnMouseUp(int x, int y, MouseButtonType button)
            {
                _drag = false;
            }

            protected override void CloseWithRightClick() => _book.CloseWithRightClick();

            private void Edit(string value, int delete = 0)
            {
                if (!_book.Writable || Doc == null || value == null)
                {
                    return;
                }
                string before = Doc.Text;
                if (!Doc.Replace(value, delete))
                {
                    _book.Notify("Edit cancelled. The text exceeds book capacity or contains unsupported characters.");
                    return;
                }
                Changed(before);
            }

            private void Changed(string before)
            {
                if (before != Doc.Text)
                {
                    _book._pages.MarkEdited();
                    _book._editedAt = Time.Ticks;
                }
                Follow();
            }

            protected override void OnTextInput(string value)
            {
                if (!string.IsNullOrEmpty(value))
                {
                    Edit(value);
                }
            }

            protected override void OnKeyDown(SDL.SDL_Keycode key, SDL.SDL_Keymod mod)
            {
                bool ctrl = Keyboard.Ctrl || (mod & (SDL.SDL_Keymod.SDL_KMOD_GUI | SDL.SDL_Keymod.SDL_KMOD_CTRL)) != 0;
                bool shift = Keyboard.Shift || (mod & SDL.SDL_Keymod.SDL_KMOD_SHIFT) != 0;
                if (Doc == null)
                {
                    if (ctrl && key == SDL.SDL_Keycode.SDLK_C)
                    {
                        var text = new StringBuilder();
                        for (int i = 0; i < _book.BookPageCount; i++)
                        {
                            if (_book._pages.Known(i))
                            {
                                text.AppendJoin('\n', _book._pages.Original(i)).AppendLine();
                            }
                        }
                        if (text.Length > 0)
                        {
                            SDL.SDL_SetClipboardText(text.ToString());
                        }
                    }
                    return;
                }
                int row = Doc.CurrentRow;
                int cursor = Doc.Cursor;
                switch (key)
                {
                    case SDL.SDL_Keycode.SDLK_A when ctrl:
                        Doc.Move(0, false);
                        Doc.Move(Doc.Text.Length, true);
                        break;
                    case SDL.SDL_Keycode.SDLK_C when ctrl:
                    case SDL.SDL_Keycode.SDLK_X when ctrl:
                        if (Doc.Start != Doc.End)
                        {
                            bool copied = SDL.SDL_SetClipboardText(Doc.Text[Doc.Start..Doc.End]);
                            if (copied && key == SDL.SDL_Keycode.SDLK_X)
                            {
                                Edit("");
                            }
                        }
                        return;
                    case SDL.SDL_Keycode.SDLK_V when ctrl:
                        OnTextInput(SDL.SDL_GetClipboardText());
                        return;
                    case SDL.SDL_Keycode.SDLK_Z when ctrl:
                    case SDL.SDL_Keycode.SDLK_Y when ctrl:
                        if (_book.Writable)
                        {
                            string before = Doc.Text;
                            Doc.Undo(shift || key == SDL.SDL_Keycode.SDLK_Y);
                            Changed(before);
                        }
                        return;
                    case SDL.SDL_Keycode.SDLK_BACKSPACE:
                        Edit("", -1);
                        return;
                    case SDL.SDL_Keycode.SDLK_DELETE:
                        Edit("", 1);
                        return;
                    case SDL.SDL_Keycode.SDLK_RETURN:
                    case SDL.SDL_Keycode.SDLK_KP_ENTER:
                        Edit("\n");
                        return;
                    case SDL.SDL_Keycode.SDLK_TAB:
                        Edit("   ");
                        return;
                    case SDL.SDL_Keycode.SDLK_LEFT:
                    case SDL.SDL_Keycode.SDLK_RIGHT:
                        bool right = key == SDL.SDL_Keycode.SDLK_RIGHT;
                        if (!shift && Doc.Start != Doc.End)
                        {
                            cursor = right ? Doc.End : Doc.Start;
                        }
                        else if (!ctrl)
                        {
                            cursor += right ? 1 : -1;
                        }
                        else if (right)
                        {
                            while (cursor < Doc.Text.Length && !char.IsWhiteSpace(Doc.Text[cursor]))
                            {
                                cursor++;
                            }
                            while (cursor < Doc.Text.Length && char.IsWhiteSpace(Doc.Text[cursor]))
                            {
                                cursor++;
                            }
                        }
                        else
                        {
                            while (cursor > 0 && char.IsWhiteSpace(Doc.Text[cursor - 1]))
                            {
                                cursor--;
                            }
                            while (cursor > 0 && !char.IsWhiteSpace(Doc.Text[cursor - 1]))
                            {
                                cursor--;
                            }
                        }
                        Doc.Move(cursor, shift);
                        break;
                    case SDL.SDL_Keycode.SDLK_UP:
                    case SDL.SDL_Keycode.SDLK_DOWN:
                    case SDL.SDL_Keycode.SDLK_PAGEUP:
                    case SDL.SDL_Keycode.SDLK_PAGEDOWN:
                        int delta = key switch
                        {
                            SDL.SDL_Keycode.SDLK_UP => -1,
                            SDL.SDL_Keycode.SDLK_DOWN => 1,
                            SDL.SDL_Keycode.SDLK_PAGEUP => -Lines,
                            _ => Lines
                        };
                        Doc.Place(row + delta, Doc.X(row, cursor), shift);
                        break;
                    case SDL.SDL_Keycode.SDLK_HOME:
                        if (ctrl || row < Doc.Rows.Count)
                        {
                            Doc.Move(ctrl ? 0 : Doc.Rows[row].Start, shift);
                        }
                        break;
                    case SDL.SDL_Keycode.SDLK_END:
                        if (ctrl)
                        {
                            Doc.Move(Doc.Text.Length, shift);
                        }
                        else
                        {
                            Doc.Place(row, BookDocument.Width, shift);
                        }
                        break;
                    case SDL.SDL_Keycode.SDLK_ESCAPE:
                        Doc.Move(cursor, false);
                        break;
                    default:
                        return;
                }
                Follow();
            }

            public void DrawPage(UltimaBatcher2D batcher, int page, int x, int y, float depth)
            {
                if (page < 0 || page >= _book.BookPageCount || !_book._pages.Known(page))
                {
                    return;
                }
                var original = _book._pages.Original(page);
                int count = Doc == null ? Math.Max(Lines, original.Length) : Lines;
                for (int i = 0; i < count; i++)
                {
                    int index = page * Lines + i;
                    int top = y + i * HEIGHT / count;
                    int height = HEIGHT / count;
                    int slot = page % 2 * BookPages.MaxRows + i;
                    string text;
                    if (Doc == null)
                    {
                        text = i < original.Length ? original[i] : "";
                    }
                    else if (index < Doc.Rows.Count)
                    {
                        var row = Doc.Rows[index];
                        if (HasKeyboardFocus && Doc.Start < row.End && Doc.End > row.Start && Doc.Start != Doc.End)
                        {
                            int start = Doc.X(index, Doc.Start);
                            Fill(batcher, x + start, top, Doc.X(index, Doc.End) - start, height, depth, true);
                        }
                        var cached = _visible[slot]?.Text;
                        text = Doc.Text.AsSpan(row.Start, row.Length).SequenceEqual(cached)
                            ? cached : Doc.Text.Substring(row.Start, row.Length);
                    }
                    else
                    {
                        text = "";
                    }
                    if (!string.IsNullOrEmpty(text))
                    {
                        var label = _visible[slot] ??= RenderedText.Create(text, 0x01B5, DefaultFont, IsNewBook);
                        if (label.Text != text)
                        {
                            label.Text = text;
                        }
                        float scale = Math.Min(1f, Math.Min((float)height / Math.Max(1, label.Height),
                            (float)BookDocument.Width / Math.Max(1, label.Width)));
                        label.Draw(batcher, x, top, depth, scale: scale);
                    }
                    if (HasKeyboardFocus && Doc?.CurrentRow == index && _book.Writable)
                    {
                        Fill(batcher, x + Doc.X(index, Doc.Cursor), top, 1, height, depth, false);
                    }
                }
            }

            private static void Fill(UltimaBatcher2D batcher, int x, int y, int width, int height, float depth, bool selection)
            {
                batcher.Draw(SolidColorTextureCache.GetTexture(selection ? Color.SteelBlue : Color.Black),
                    new Rectangle(x, y, width, height), ShaderHueTranslator.GetHueVector(0, false, selection ? 0.5f : 1f), depth);
            }

            public override void Dispose()
            {
                _drag = false;
                foreach (var row in _visible)
                {
                    row?.Destroy();
                }
                if (HasKeyboardFocus)
                {
                    UIManager.SystemChat?.TextBoxControl?.SetKeyboardFocus();
                }
                base.Dispose();
            }
        }
    }
}
