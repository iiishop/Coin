using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Sockets;
using Coin.Menu.Lan;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Coin.Menu
{
    [RequireComponent(typeof(CanvasGroup))]
    internal sealed class MultiplayerLobby : MonoBehaviour
    {
        private const float TableX = 430f;
        private const float TableWidth = 995f;
        private const float RowTop = 292f;
        private const float RowSpacing = 75f;

        private static readonly Color Ink = new Color32(31, 34, 31, 255);
        private static readonly Color Muted = new Color32(110, 109, 100, 255);
        private static readonly Color Red = new Color32(189, 75, 50, 255);
        private static readonly Color MenuFocus = new Color32(36, 58, 52, 255);
        private static readonly Color PaperWhite = new Color32(248, 245, 235, 255);
        private static readonly Color Surface = new Color32(193, 188, 174, 97);
        private static readonly Color SurfaceHover = new Color32(175, 168, 152, 147);
        private static readonly Color RowFill = new Color32(202, 197, 182, 70);
        private static readonly Color RowHover = new Color32(180, 173, 155, 138);
        private static readonly Color Rule = new Color32(133, 129, 116, 83);
        private static readonly Color LobbyGreen = new Color32(91, 158, 79, 255);

        [SerializeField] private Font bodyFont;
        [SerializeField] private Font boldFont;
        [SerializeField] private Font displayFont;
        [SerializeField] private Sprite roundedPanel;
        [SerializeField] private Sprite menuArrow;
        [SerializeField] private ushort sessionPort = LanProtocol.SessionPort;

        private readonly SortedDictionary<string, DiscoveredRoom> rooms = new(StringComparer.Ordinal);
        private readonly List<string> expired = new();
        private readonly List<string> chatLines = new();
        private RectTransform browser;
        private RectTransform roomPage;
        private RectTransform dialog;
        private CanvasGroup browserGroup;
        private CanvasGroup roomGroup;
        private RectTransform list;
        private readonly List<Button> rows = new();
        private Text serverCount;
        private Text emptyList;
        private Text feedback;
        private Text roomTitle;
        private Text roomCount;
        private Text roster;
        private Text chat;
        private Text roomFeedback;
        private Text leaveRoomLabel;
        private InputField search;
        private InputField chatInput;
        private Button leaveSeat;
        private Button startTrial;
        private Button shootCoin;
        private Button dismissTrial;
        private Text trialStatus;
        private CoinTrialGraphic trialView;
        private CoinTrialPrediction trial;
        private Color32 trialLeft;
        private Color32 trialRight;
        private readonly Button[] seats = new Button[LanProtocol.SeatCount];
        private readonly Text[] seatLabels = new Text[LanProtocol.SeatCount];
        private readonly Button[] swatches = new Button[LanProtocol.SeatCount];
        private readonly Image[] swatchColors = new Image[LanProtocol.SeatCount];
        private LanDiscovery discovery;
        private LobbyClient client;
        private LanServer server;
        private bool launching;
        private bool hosting;
        private bool dirty;

        internal Button FirstOption { get; private set; }
        internal Button Back { get; private set; }

        internal void Build()
        {
            var root = (RectTransform)transform;
            browser = Place(root, "Browser", new Rect(0, 0, 1490, 824));
            browserGroup = browser.gameObject.AddComponent<CanvasGroup>();
            BuildSidebar(browser);
            BuildSearchBar(browser);
            BuildRoomList(browser);
            BuildActions(browser);
            BuildLobby(root);

            var adapters = new JoinAdapters();
            adapters.Register(LanProtocol.Transport, LanTransport.Connect);
            client = new LobbyClient(adapters);
            client.StateChanged += OnJoinState;
            client.Received += OnSessionMessage;
            search.SetTextWithoutNotify("");
            FilterRooms("");
        }

        internal void ResetView()
        {
            search.SetTextWithoutNotify("");
            feedback.text = "";
            Refresh();
        }

        private void Refresh()
        {
            try
            {
                discovery ??= new LanDiscovery(false);
                discovery.Query(Time.unscaledTimeAsDouble);
            }
            catch (SocketException)
            {
                feedback.text = "无法启动局域网发现";
            }
        }

        private void BuildSidebar(RectTransform page)
        {
            var kicker = Label(page, "Kicker", "A  G A M E  O F  M O M E N T U M .", 21, Muted,
                new Rect(68, 38, 355, 44));
            kicker.rectTransform.localScale = new Vector3(1.12f, 1, 1);
            var title = Label(page, "Title First Line", "SERVER", 73, Ink,
                new Rect(65, 115, 366, 83), displayFont);
            title.rectTransform.localScale = new Vector3(0.94f, 1, 1);
            title = Label(page, "Title Second Line", "BROWSER.", 73, Ink,
                new Rect(65, 186, 380, 83), displayFont);
            title.rectTransform.localScale = new Vector3(0.94f, 1, 1);
            Panel(page, "Red Accent", new Rect(68, 297, 50, 8), Red);
            Label(page, "Build Caption", "D E V E L O P M E N T  B U I L D  /  0 . 1", 18, Muted,
                new Rect(68, 756, 345, 41));

            var sidebar = Place(page, "Sidebar", new Rect(45, 355, 350, 125));
            var navigation = sidebar.gameObject.AddComponent<MenuNavigation>();
            FirstOption = SidebarOption(sidebar, navigation, "LAN", "局域网 / LAN", 0, Muted);
            FirstOption.onClick.AddListener(Refresh);
            Back = SidebarOption(sidebar, navigation, "Back", "返回", 65, Ink);
        }

        private Button SidebarOption(RectTransform parent, MenuNavigation navigation,
            string name, string caption, int top, Color textColor)
        {
            const float width = 322f;
            const float height = 49f;
            var button = HitTarget(parent, name, new Rect(0, top, width, height));
            var root = (RectTransform)button.transform;
            var highlight = Panel(root, "Highlight", new Rect(0, 0, width, height), MenuFocus, roundedPanel);
            highlight.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            highlight.rectTransform.anchoredPosition = new Vector2(width * 0.5f, -height * 0.5f);
            var label = Label(root, "Label", caption, 24, textColor, new Rect(23, 0, 246, height));
            var arrow = Panel(root, "Arrow", new Rect(width - 32, 17, 15, 15), PaperWhite, menuArrow);
            button.gameObject.AddComponent<MenuOption>()
                .Configure(navigation, highlight, arrow, label, boldFont, textColor, PaperWhite);
            return button;
        }

        private void BuildSearchBar(RectTransform page)
        {
            serverCount = Label(page, "Server Count", string.Empty, 21, Muted, new Rect(445, 143, 229, 41));
            serverCount.supportRichText = true;
            var refresh = AnimatedButton(page, "Refresh", new Rect(677, 143, 139, 41), Surface, SurfaceHover);
            Label(refresh.visual, "Label", "刷新", 21, Ink, new Rect(69, 0, 59, 41));
            LobbyIcon.Draw(Place(refresh.visual, "Refresh Icon", new Rect(26, 9, 23, 23)),
                LobbyIcon.Shape.Refresh, Muted);
            refresh.button.onClick.AddListener(Refresh);
            Panel(page, "Search Divider", new Rect(857, 150, 1, 26), Rule);

            var searchBackground = Panel(page, "Search", new Rect(897, 143, 365, 41), Surface, roundedPanel);
            searchBackground.pixelsPerUnitMultiplier = 0.65f;
            searchBackground.raycastTarget = true;
            LobbyIcon.Draw(Place(searchBackground.rectTransform, "Search Icon", new Rect(15, 9, 24, 24)),
                LobbyIcon.Shape.Search, Muted);
            var searchArea = new Rect(50, 0, 304, 41);
            var value = Label(searchBackground.rectTransform, "Value", string.Empty, 20, Ink, searchArea);
            var prompt = Label(searchBackground.rectTransform, "Placeholder", "搜索服务器名称…", 20,
                new Color32(116, 115, 107, 255), searchArea);
            search = searchBackground.gameObject.AddComponent<InputField>();
            search.targetGraphic = searchBackground;
            search.textComponent = value;
            search.placeholder = prompt;
            search.lineType = InputField.LineType.SingleLine;
            search.characterLimit = 64;
            search.onValueChanged.AddListener(FilterRooms);
        }

        private void BuildRoomList(RectTransform page)
        {
            Label(page, "Name Header", "名称", 21, Muted, new Rect(464, 221, 200, 44));
            Label(page, "Status Header", "状态", 21, Muted, new Rect(838, 221, 122, 44));
            Label(page, "Players Header", "人数", 21, Muted, new Rect(1022, 221, 96, 44));
            Label(page, "Ping Header", "延迟", 21, Muted, new Rect(1156, 221, 95, 44));
            Panel(page, "Header Rule", new Rect(TableX, 268, TableWidth, 1.5f), Rule);
            Panel(page, "Footer Rule", new Rect(TableX, 643, TableWidth, 1.5f), Rule);

            var viewport = Panel(page, "Room Viewport", new Rect(TableX, RowTop, TableWidth, 298), Color.clear);
            viewport.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            list = Place(viewport.rectTransform, "Rooms", new Rect(0, 0, TableWidth, 298));
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport.rectTransform;
            scroll.content = list;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            emptyList = Label(page, "Empty List", "未找到匹配的房间", 21, Muted, new Rect(464, 305, 400, 35));
            feedback = Label(page, "Feedback", "", 19, Muted, new Rect(451, 597, 895, 36));
        }

        private void BuildActions(RectTransform page)
        {
            ActionButton(page, "Direct Connect", "直接连接", new Rect(961, 689, 218, 63))
                .onClick.AddListener(ShowDirect);
            ActionButton(page, "Create Server", "创建服务器", new Rect(1199, 689, 226, 63), true)
                .onClick.AddListener(ShowCreate);
        }

        private void FilterRooms(string query)
        {
            int count = 0;
            string term = query.Trim();
            foreach (var found in rooms.Values)
            {
                var room = found.Room;
                if (room.name.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                if (count == rows.Count)
                {
                    var row = AnimatedButton(list, $"Room {count + 1}", new Rect(0, count * RowSpacing,
                        TableWidth, 61), RowFill, RowHover, 1.009f);
                    rows.Add(row.button);
                    LobbyIcon.Draw(Place(row.visual, "Lock", new Rect(25, 19, 22, 23)), LobbyIcon.Shape.Lock, Muted);
                    Label(row.visual, "Name", "", 24, Ink, new Rect(69, 0, 317, 61), boldFont)
                        .horizontalOverflow = HorizontalWrapMode.Wrap;
                    LobbyIcon.Draw(Place(row.visual, "Status Dot", new Rect(389, 24, 13, 13)),
                        LobbyIcon.Shape.Dot, LobbyGreen);
                    Label(row.visual, "Status", "", 21, Muted, new Rect(414, 0, 136, 61));
                    Label(row.visual, "Players", "", 22, Ink, new Rect(595, 0, 104, 61));
                    Label(row.visual, "Ping", "", 22, Ink, new Rect(728, 0, 123, 61));
                    LobbyIcon.Draw(Place(row.visual, "Join Arrow", new Rect(951, 23, 15, 15)),
                        LobbyIcon.Shape.Chevron, Red);
                }

                var button = rows[count++];
                var visual = button.transform.Find("Visual");
                visual.Find("Lock").gameObject.SetActive(room.locked);
                visual.Find("Name").GetComponent<Text>().text = room.name;
                visual.Find("Status").GetComponent<Text>().text = room.online < room.capacity ? "大厅中" : "已满";
                visual.Find("Players").GetComponent<Text>().text = $"{room.online} / {room.capacity}";
                visual.Find("Ping").GetComponent<Text>().text = $"{found.Ping} ms";
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(() => BeginJoin(found.Target));
                button.gameObject.SetActive(true);
            }
            for (int i = count; i < rows.Count; i++)
                rows[i].gameObject.SetActive(false);

            list.sizeDelta = new Vector2(TableWidth, Mathf.Max(298, count * RowSpacing));
            serverCount.text = $"发现 <color=#222522>{count}</color> 个服务器";
            emptyList.gameObject.SetActive(count == 0);
        }

        private void OnDiscovery(DiscoveredRoom found)
        {
            if (rooms.Count >= 64 && !rooms.ContainsKey(found.Room.roomId))
                return;
            rooms[found.Room.roomId] = found;
            dirty = true;
        }

        private void BeginJoin(JoinTarget target, string ticket = null) =>
            client.Begin(target, Time.unscaledTimeAsDouble, ticket);

        private void ShowDirect()
        {
            var panel = ShowDialog("Direct Dialog", "直接连接",
                $"输入 IPv4 或主机名，可附端口（默认 {LanProtocol.SessionPort}）。");
            var address = Field(panel, "Server Address", "例如 localhost:38384", 0,
                new Rect(36, 119, 528, 52));
            var error = Label(panel, "Address Error", "", 19, Red, new Rect(36, 180, 528, 40));
            ActionButton(panel, "Join Address", "加入服务器", new Rect(341, 248, 223, 52), true)
                .onClick.AddListener(() =>
                {
                    if (!DirectJoinAddress.TryParse(address.text, out var destination, out string message))
                    {
                        error.text = message;
                        return;
                    }
                    client.BeginDirect(destination, Time.unscaledTimeAsDouble);
                });
            DialogCancel(panel, DismissDialog);
            address.ActivateInputField();
        }

        private void ShowCreate()
        {
            var panel = ShowDialog("Create Dialog", "创建服务器", "最大游玩人数   2（固定）", 437);
            var name = Field(panel, "Server Name", "输入服务器名称", 40, new Rect(36, 115, 528, 45));
            int capacity = 4;
            Label(panel, "Capacity Label", "最大容纳人数", 22, Ink, new Rect(36, 168, 230, 45));
            var count = Label(panel, "Capacity", "4", 22, Ink, new Rect(415, 168, 49, 45),
                anchor: TextAnchor.MiddleCenter);
            ActionButton(panel, "Capacity Down", "−", new Rect(344, 168, 60, 45)).onClick.AddListener(() =>
                count.text = (capacity = Mathf.Max(2, capacity - 1)).ToString());
            ActionButton(panel, "Capacity Up", "+", new Rect(484, 168, 80, 45)).onClick.AddListener(() =>
                count.text = (capacity = Mathf.Min(16, capacity + 1)).ToString());

            var password = Field(panel, "Create Password", "输入房间密码", 64, new Rect(36, 273, 528, 45), true);
            password.gameObject.SetActive(false);
            bool locked = false;
            var toggle = ActionButton(panel, "Lock Room", "密码   关闭", new Rect(36, 223, 220, 42));
            var caption = toggle.transform.Find("Visual/Label").GetComponent<Text>();
            toggle.onClick.AddListener(() =>
            {
                locked = !locked;
                caption.text = locked ? "密码   启用" : "密码   关闭";
                password.gameObject.SetActive(locked);
            });

            var status = Label(panel, "Create Error", "", 18, Red, new Rect(36, 322, 528, 38));
            ActionButton(panel, "Start Room", "创建并加入", new Rect(341, 365, 223, 52), true)
                .onClick.AddListener(() =>
                {
                    string room = LanProtocol.Clean(name.text, 40);
                    if (room.Length == 0 || locked && string.IsNullOrEmpty(password.text))
                    {
                        status.text = "请填写服务器名称及已启用的密码";
                        return;
                    }
                    if (!launching && server == null)
                        StartCoroutine(StartServer(room, capacity, locked ? password.text : ""));
                });
            DialogCancel(panel, DismissDialog, 365);
            name.ActivateInputField();
        }

        private IEnumerator StartServer(string name, int capacity, string password)
        {
            launching = true;
            ShowDialog("Starting Server", "正在创建服务器", "");
            var load = SceneManager.LoadSceneAsync("Server", LoadSceneMode.Additive);
            yield return load;
            var scene = SceneManager.GetSceneByName("Server");
            try
            {
                foreach (var root in scene.GetRootGameObjects())
                    if (root.TryGetComponent(out server))
                        break;
                if (server == null)
                    throw new InvalidOperationException("服务器场景未配置");
                server.StartRoom(name, capacity, password, sessionPort, FinishServer);
                hosting = true;
                BeginJoin(new JoinTarget(LanProtocol.Transport, $"127.0.0.1:{sessionPort}"), server.HostTicket);
            }
            catch (Exception error) when (error is SocketException || error is InvalidOperationException)
            {
                FinishServer(scene);
                DismissDialog();
                feedback.text = "无法开服，请确认局域网端口可用";
                Debug.LogWarning($"[LAN server] startup failed: {error.Message}");
            }
            launching = false;
        }

        private void FinishServer(Scene scene)
        {
            server = null;
            if (scene.isLoaded)
                SceneManager.UnloadSceneAsync(scene);
        }

        private void OnJoinState(JoinState state, string message)
        {
            DismissDialog();
            switch (state)
            {
                case JoinState.Idle:
                    if (hosting)
                        server?.CloseRoom();
                    hosting = false;
                    FinishTrial();
                    chatLines.Clear();
                    chat.text = roomFeedback.text = "";
                    chatInput.SetTextWithoutNotify("");
                    roomPage.gameObject.SetActive(false);
                    browser.gameObject.SetActive(true);
                    if (!string.IsNullOrEmpty(message))
                        Refresh();
                    feedback.text = message;
                    break;
                case JoinState.Connecting:
                    var pending = ShowDialog("Joining Dialog", message, "");
                    DialogCancel(pending, () => client.Cancel("已取消加入"));
                    break;
                case JoinState.Password:
                    var passwordPanel = ShowDialog("Password Dialog", "加入服务器", message);
                    var password = Field(passwordPanel, "Join Password", "输入服务器密码", 64,
                        new Rect(36, 119, 528, 52), true);
                    ActionButton(passwordPanel, "Submit Password", "验证并加入", new Rect(341, 248, 223, 52), true)
                        .onClick.AddListener(() => client.Submit(password.text, Time.unscaledTimeAsDouble));
                    DialogCancel(passwordPanel, () => client.Cancel("已取消加入"));
                    password.ActivateInputField();
                    break;
            }
        }

        private RectTransform ShowDialog(string name, string title, string caption, int height = 322)
        {
            DismissDialog();
            EventSystem.current?.SetSelectedGameObject(null);
            MenuMotion.EnableInput(browserGroup, false);
            MenuMotion.EnableInput(roomGroup, false);
            var shield = Panel((RectTransform)transform, name, new Rect(0, 0, 1490, 824),
                new Color32(32, 34, 30, 126));
            shield.raycastTarget = true;
            dialog = shield.rectTransform;
            var panel = Panel(dialog, "Panel", new Rect(445, (824 - height) / 2f, 600, height),
                PaperWhite, roundedPanel).rectTransform;
            Label(panel, "Title", title, 34, Ink, new Rect(36, 22, 528, 52), boldFont);
            Label(panel, "Caption", caption, 21, Muted, new Rect(36, 71, 528, 42));
            if (CoinTrialDiagnostics.LobbyUi)
                Debug.Log($"[LAN UI] open {name}");
            return panel;
        }

        private void DialogCancel(RectTransform panel, Action cancel, int top = 248)
        {
            var button = ActionButton(panel, "Cancel", "取消", new Rect(36, top, 150, 52));
            button.onClick.AddListener(() => cancel());
            EventSystem.current?.SetSelectedGameObject(button.gameObject);
        }

        private void DismissDialog()
        {
            if (dialog != null)
            {
                dialog.gameObject.SetActive(false);
                Destroy(dialog.gameObject);
                dialog = null;
            }
            MenuMotion.EnableInput(browserGroup, true);
            MenuMotion.EnableInput(roomGroup, true);
        }

        private InputField Field(RectTransform parent, string name, string hint, int limit, Rect size,
            bool masked = false)
        {
            var box = Panel(parent, name, size, Surface, roundedPanel);
            box.raycastTarget = true;
            var content = new Rect(14, 0, size.width - 28, size.height);
            var field = box.gameObject.AddComponent<InputField>();
            field.targetGraphic = box;
            field.textComponent = Label(box.rectTransform, "Value", "", 22, Ink, content);
            field.placeholder = Label(box.rectTransform, "Placeholder", hint, 21, Muted, content);
            field.contentType = masked ? InputField.ContentType.Password : InputField.ContentType.Standard;
            field.characterLimit = limit;
            return field;
        }

        private void BuildLobby(RectTransform root)
        {
            roomPage = Place(root, "Room Lobby", new Rect(0, 0, 1490, 824));
            roomGroup = roomPage.gameObject.AddComponent<CanvasGroup>();
            Label(roomPage, "Lobby Title", "ROOM LOBBY.", 52, Ink, new Rect(68, 86, 383, 95), displayFont);
            roomTitle = Label(roomPage, "Room Title", "", 30, Ink, new Rect(470, 98, 665, 48), boldFont);
            roomCount = Label(roomPage, "Room Occupancy", "", 21, Muted, new Rect(471, 151, 420, 33));
            startTrial = ActionButton(roomPage, "Start Trial", "开始双币样例", new Rect(933, 148, 223, 42));
            startTrial.onClick.AddListener(() => client.Request(MessageKind.StartTrial));
            Panel(roomPage, "Lobby Accent", new Rect(68, 184, 50, 7), Red);
            roster = Label(roomPage, "Members", "", 20, Ink, new Rect(68, 255, 345, 398),
                anchor: TextAnchor.UpperLeft);
            roomFeedback = Label(roomPage, "Room Feedback", "", 20, Red, new Rect(475, 707, 875, 36));

            for (int i = 0; i < seats.Length; i++)
            {
                int seat = i;
                float x = 470 + i * 460;
                seats[i] = ActionButton(roomPage, $"Seat {i + 1}", "", new Rect(x + 73, 212, 349, 60));
                seatLabels[i] = seats[i].transform.Find("Visual/Label").GetComponent<Text>();
                seats[i].onClick.AddListener(() => client.Request(MessageKind.Claim, seat));
                swatches[i] = ActionButton(roomPage, $"Seat Color {i + 1}", "", new Rect(x, 212, 64, 60));
                swatchColors[i] = Panel((RectTransform)swatches[i].transform, "Swatch",
                    new Rect(11, 10, 42, 40), Muted, roundedPanel);
                swatches[i].onClick.AddListener(ShowColors);
            }

            leaveSeat = ActionButton(roomPage, "Leave Seat", "退出座位", new Rect(1197, 287, 155, 45));
            leaveSeat.onClick.AddListener(() => client.Request(MessageKind.LeaveSeat));
            var leave = ActionButton(roomPage, "Exit Room", "退出大厅", new Rect(68, 697, 268, 55), true);
            leaveRoomLabel = leave.transform.Find("Visual/Label").GetComponent<Text>();
            leave.onClick.AddListener(() => client.Cancel(hosting ? "已关闭服务器" : "已退出大厅"));

            Panel(roomPage, "Chat Paper", new Rect(470, 354, 882, 264), RowFill, roundedPanel);
            chat = Label(roomPage, "Chat Log", "", 20, Ink, new Rect(493, 370, 836, 228),
                anchor: TextAnchor.LowerLeft);
            chat.horizontalOverflow = HorizontalWrapMode.Wrap;
            chat.verticalOverflow = VerticalWrapMode.Truncate;
            chatInput = Field(roomPage, "Chat Input", "输入聊天消息", 160, new Rect(470, 632, 704, 55));
            ActionButton(roomPage, "Send Chat", "发送", new Rect(1191, 632, 161, 55), true)
                .onClick.AddListener(() =>
                {
                    var line = LanProtocol.Clean(chatInput.text, 160);
                    if (line.Length > 0 && client.Request(MessageKind.Chat, text: line))
                        chatInput.SetTextWithoutNotify("");
                });
            roomPage.gameObject.SetActive(false);
        }

        private void ShowColors()
        {
            var panel = ShowDialog("Color Dialog", "选择座位颜色", "每个座位使用不同的颜色。");
            for (int i = 0; i < LanProtocol.Palette.Length; i++)
            {
                int index = i;
                var button = AnimatedButton(panel, $"Color {i + 1}", new Rect(36 + 90 * i, 131, 69, 61),
                    LanProtocol.Palette[i], (Color)LanProtocol.Palette[i] * 0.83f).button;
                button.onClick.AddListener(() =>
                {
                    client.Request(MessageKind.Color, index);
                    DismissDialog();
                });
                foreach (var member in client.Snapshot.members)
                    if (member.id != client.MemberId && member.color == index)
                        button.interactable = false;
            }
            DialogCancel(panel, DismissDialog);
        }

        private void OnSessionMessage(Message message)
        {
            switch (message.kind)
            {
                case MessageKind.Lobby when client.Snapshot != null:
                    RenderLobby(client.Snapshot);
                    break;
                case MessageKind.Notice:
                    roomFeedback.text = message.text;
                    Debug.Log($"[LAN client] notice={message.text}");
                    break;
                case MessageKind.Chat:
                    chatLines.Add($"玩家 {message.number}   {message.text}");
                    if (chatLines.Count > 7)
                        chatLines.RemoveAt(0);
                    chat.text = string.Join("\n", chatLines);
                    Debug.Log($"[LAN client] chat from member={message.number}");
                    break;
                case MessageKind.TrialStarted:
                    StartTrial(message);
                    break;
                case MessageKind.TrialFrames when trial?.Epoch == message.number:
                    try
                    {
                        foreach (var frame in message.frames)
                            trial.Confirm(frame);
                    }
                    catch (Exception error) when (error is InvalidOperationException || error is System.IO.InvalidDataException)
                    {
                        FinishTrial();
                        roomFeedback.text = "双币状态校验失败";
                        Debug.LogWarning($"[coins client] {error.Message}");
                    }
                    break;
                case MessageKind.ShotRejected when trial?.Epoch == message.number:
                    trial.Reject(message.request);
                    break;
                case MessageKind.TrialAborted when trial?.Epoch == message.number:
                    FinishTrial();
                    roomFeedback.text = message.text;
                    break;
            }
        }

        private void StartTrial(Message start)
        {
            if (start.text != CoinWorld.Configuration || start.frames?.Length != 1 ||
                start.frames[0].tick != 0 || start.frames[0].hash != start.frames[0].CalculateHash() ||
                start.seat < 0 || start.seat >= LanProtocol.SeatCount)
            {
                roomFeedback.text = "双币样例版本或初始状态不同";
                return;
            }

            FinishTrial();
            trialLeft = swatchColors[0].color;
            trialRight = swatchColors[1].color;
            trial = new CoinTrialPrediction(start, Time.unscaledTimeAsDouble);
            var panel = ShowDialog("Coin Trial", "双币碰撞样例", "点击出手，让座位上的硬币相撞。", 416);
            var track = Panel(panel, "Coin Track", new Rect(36, 127, 528, 170), Surface, roundedPanel);
            track.gameObject.AddComponent<RectMask2D>();
            Panel(track.rectTransform, "Track Line", new Rect(0, 84, 528, 1), Rule);
            trialView = Place(track.rectTransform, "Live Coins", new Rect(0, 0, 528, 170))
                .gameObject.AddComponent<CoinTrialGraphic>();
            trialView.raycastTarget = false;
            trialStatus = Label(panel, "Trial Status", "", 19, Muted, new Rect(36, 306, 528, 40));
            dismissTrial = ActionButton(panel, "Return From Trial", "返回大厅", new Rect(36, 354, 170, 48));
            dismissTrial.onClick.AddListener(FinishTrial);
            shootCoin = ActionButton(panel, "Flick Coin", "弹出硬币", new Rect(341, 354, 223, 48), true);
            shootCoin.onClick.AddListener(() => trial.Shoot((epoch, tick) =>
                client.SendRequest(new Message(MessageKind.Shoot, tick.ToString(System.Globalization.CultureInfo.InvariantCulture), epoch))));
        }

        private void FinishTrial()
        {
            if (trial == null)
                return;
            trial.Dispose();
            trial = null;
            DismissDialog();
        }

        private void UpdateTrial(double now)
        {
            if (trial == null)
                return;
            trial.Poll(now);
            var frame = trial.Current;
            trialView.Show(frame, trialLeft, trialRight);
            SetActionAvailable(shootCoin, trial.CanShoot);
            SetActionAvailable(dismissTrial, trial.Complete);
            string status = trial.Complete ? "样例结束" : frame.contact.phase == 1 || frame.contact.phase == 2
                ? "碰撞" : $"{(frame.leftShot == 0 ? "左币待出手" : "左币已出手")}   /   {(frame.rightShot == 0 ? "右币待出手" : "右币已出手")}";
            if (trialStatus.text != status)
                trialStatus.text = status;
        }

        private void RenderLobby(LobbySnapshot snapshot)
        {
            if (!roomPage.gameObject.activeSelf)
            {
                browser.gameObject.SetActive(false);
                roomPage.gameObject.SetActive(true);
            }
            roomTitle.text = snapshot.room;
            roomCount.text = $"房间人数  {snapshot.members.Length} / {snapshot.capacity}";
            leaveRoomLabel.text = hosting ? "关闭服务器" : "退出大厅";
            var members = new List<string>();
            foreach (var member in snapshot.members)
                members.Add($"玩家 {member.id}{(member.host ? " · 房主" : "")}{(member.id == client.MemberId ? " · 你" : "")}" +
                    (member.seat < 0 ? "  /  旁观" : $"  /  座位 {member.seat + 1}"));
            roster.text = string.Join("\n", members);
            bool seated = false;
            for (int i = 0; i < seats.Length; i++)
            {
                LobbyMember occupant = Array.Find(snapshot.members, member => member.seat == i);
                bool own = occupant?.id == client.MemberId;
                seated |= own;
                seats[i].interactable = occupant == null;
                seatLabels[i].text = occupant == null ? $"座位 {i + 1}   入座" : $"座位 {i + 1}   玩家 {occupant.id}";
                swatches[i].gameObject.SetActive(occupant != null);
                swatches[i].interactable = own;
                if (occupant != null && occupant.color >= 0 && occupant.color < LanProtocol.Palette.Length)
                    swatchColors[i].color = LanProtocol.Palette[occupant.color];
            }
            leaveSeat.gameObject.SetActive(seated);
            startTrial.gameObject.SetActive(hosting);
            var left = Array.Find(snapshot.members, member => member.seat == 0);
            var right = Array.Find(snapshot.members, member => member.seat == 1);
            SetActionAvailable(startTrial, left != null && right != null);
            Debug.Log($"[LAN client] lobby revision={snapshot.revision} members={snapshot.members.Length} " +
                $"seats={left?.id ?? 0},{right?.id ?? 0} colors={left?.color ?? -1},{right?.color ?? -1}");
        }

        private void Update()
        {
            double now = Time.unscaledTimeAsDouble;
            client?.Poll(now);
            UpdateTrial(now);
            if (discovery == null || !browser.gameObject.activeSelf)
                return;
            discovery.Browse(now, OnDiscovery);
            foreach (var entry in rooms)
                if (now - entry.Value.Seen >= 3)
                    expired.Add(entry.Key);
            foreach (var key in expired)
                rooms.Remove(key);
            if (dirty || expired.Count > 0)
            {
                FilterRooms(search.text);
                expired.Clear();
                dirty = false;
            }
        }

        private void OnDisable()
        {
            FinishTrial();
            discovery?.Dispose();
            discovery = null;
            rooms.Clear();
            dirty = true;
            server?.CloseRoom();
            client?.Dispose();
            if (dialog != null)
                DismissDialog();
        }

        private Button ActionButton(RectTransform parent, string name, string caption, Rect bounds, bool primary = false)
        {
            var control = AnimatedButton(parent, name, bounds, primary ? Red : Surface,
                primary ? new Color32(164, 52, 32, 255) : SurfaceHover);
            control.visual.gameObject.AddComponent<CanvasGroup>();
            Label(control.visual, "Label", caption, 24, primary ? PaperWhite : Ink,
                new Rect(Vector2.zero, bounds.size), boldFont, TextAnchor.MiddleCenter);
            return control.button;
        }

        private static void SetActionAvailable(Button button, bool available)
        {
            if (button.interactable == available)
                return;
            button.interactable = available;
            button.transform.GetChild(0).GetComponent<CanvasGroup>().alpha = available ? 1f : .55f;
        }

        private (Button button, RectTransform visual) AnimatedButton(RectTransform parent, string name, Rect bounds,
            Color fill, Color hover, float hoverScale = 1.035f)
        {
            var button = HitTarget(parent, name, bounds);
            var visual = Place((RectTransform)button.transform, "Visual", new Rect(Vector2.zero, bounds.size));
            visual.pivot = new Vector2(0.5f, 0.5f);
            visual.anchoredPosition = new Vector2(bounds.width, -bounds.height) * 0.5f;
            var background = Panel(visual, "Background", new Rect(Vector2.zero, bounds.size), fill, roundedPanel);
            background.pixelsPerUnitMultiplier = 0.65f;
            button.gameObject.AddComponent<MenuButtonMotion>().Configure(visual, background, hover, hoverScale);
            return (button, visual);
        }

        private static Button HitTarget(RectTransform parent, string name, Rect bounds)
        {
            // The visual can shrink independently of the stable pointer target.
            var target = Panel(parent, name, bounds, Color.clear);
            target.raycastTarget = true;
            target.canvasRenderer.cullTransparentMesh = false;
            var button = target.gameObject.AddComponent<Button>();
            button.targetGraphic = target;
            button.transition = Selectable.Transition.None;
            return button;
        }

        private static RectTransform Place(RectTransform parent, string name, Rect bounds)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(bounds.x, -bounds.y);
            rect.sizeDelta = bounds.size;
            return rect;
        }

        private static Image Panel(RectTransform parent, string name, Rect bounds, Color color, Sprite sprite = null)
        {
            var image = Place(parent, name, bounds).gameObject.AddComponent<Image>();
            image.color = color;
            image.sprite = sprite;
            image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = false;
            return image;
        }

        private Text Label(RectTransform parent, string name, string content, int size, Color color, Rect bounds,
            Font font = null, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var label = Place(parent, name, bounds).gameObject.AddComponent<Text>();
            label.font = font != null ? font : bodyFont;
            label.fontSize = size;
            label.color = color;
            label.alignment = anchor;
            label.supportRichText = false;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = content;
            return label;
        }

    }
}
