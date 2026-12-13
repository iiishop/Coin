using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class MultiplayerMenuTests
{
    private static readonly Vector2 Outside = Vector2.one;
    private Mouse mouse;
    private InputSettings.BackgroundBehavior originalBackground;
    private InputSettings.EditorInputBehaviorInPlayMode originalEditorInput;
    private Random.State originalRandom;

    [SetUp]
    public void SetUpInput()
    {
        originalRandom = Random.state;
        originalBackground = InputSystem.settings.backgroundBehavior;
        originalEditorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode =
            InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        mouse = InputSystem.AddDevice<Mouse>();
    }

    [TearDown]
    public void RestoreInput()
    {
        InputSystem.RemoveDevice(mouse);
        InputSystem.settings.backgroundBehavior = originalBackground;
        InputSystem.settings.editorInputBehaviorInPlayMode = originalEditorInput;
        Random.state = originalRandom;
    }

    [UnityTest]
    public IEnumerator CoinTransitionsWithoutSwappingDuringCarouselExit() =>
        SeeModelTransition(5, "DEA-561 Coin 20", duringExit: true);

    [UnityTest]
    public IEnumerator CastleTransitionsFromTheLivePose() => SeeModelTransition(1, "DEA-563 Main Castle");

    [UnityTest]
    public IEnumerator LateDnsResultLeavesNewRoomAndConnectionIntact()
    {
        const string roomName = "Late DNS test room";
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        yield return LoadMenu(5);
        yield return Click(Point(Find<Button>("Multiplayer")));
        yield return new WaitForSecondsRealtime(0.9f);

        var lobby = GameObject.Find("Multiplayer Lobby").GetComponents<MonoBehaviour>()
            .Single(behaviour => behaviour.GetType().Name == "MultiplayerLobby");
        var client = lobby.GetType().GetField("client", instance).GetValue(lobby);
        var oldLookup = new TaskCompletionSource<IPAddress[]>();
        var oldLookupStarted = false;
        System.Func<string, Task<IPAddress[]>> resolve = host =>
        {
            if (host != "old.invalid")
                return Dns.GetHostAddressesAsync(host);
            oldLookupStarted = true;
            return oldLookup.Task;
        };
        client.GetType().GetField("resolveHost", instance)?.SetValue(client, resolve);

        var serverObject = new GameObject("Direct join socket fixture");
        try
        {
            ushort port;
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Any, 0)))
                port = (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
            var serverType = System.Type.GetType("Coin.Menu.Lan.LanServer, Assembly-CSharp", throwOnError: true);
            var server = serverObject.AddComponent(serverType);
            serverType.GetMethod("StartRoom", instance).Invoke(server,
                new object[] { roomName, 4, "", port, (System.Action<Scene>)(_ => Object.Destroy(serverObject)) });

            yield return SubmitDirect("old.invalid:1");
            Assert.That(GameObject.Find("Joining Dialog"), Is.Not.Null,
                "The menu must accept a hostname and show cancellable join progress while DNS is pending.");
            Assert.That(oldLookupStarted, Is.True);
            yield return Click(Point(Find<Button>("Cancel")));
            Assert.That(Find<Text>("Feedback").text, Is.EqualTo("已取消加入"));

            yield return SubmitDirect($"localhost:{port}");
            double deadline = Time.realtimeSinceStartupAsDouble + 8;
            yield return new WaitUntil(() => GameObject.Find("Room Lobby") != null ||
                Time.realtimeSinceStartupAsDouble >= deadline);
            Assert.That(Find<Text>("Room Title").text, Is.EqualTo(roomName));
            var linkField = client.GetType().GetField("link", instance);
            var activeLink = linkField.GetValue(client);
            Assert.That(activeLink, Is.Not.Null);
            var admittedRoom = GameObject.Find("Room Lobby");

            oldLookup.SetResult(new[] { IPAddress.Loopback });
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(linkField.GetValue(client), Is.SameAs(activeLink));
            Assert.That(GameObject.Find("Room Lobby"), Is.SameAs(admittedRoom));
            Assert.That(Find<Text>("Room Title").text, Is.EqualTo(roomName));
            Assert.That(GameObject.Find("Joining Dialog"), Is.Null);
            Assert.That(GameObject.Find("Browser"), Is.Null);
        }
        finally
        {
            Object.Destroy(serverObject);
        }
    }

    private IEnumerator SubmitDirect(string destination)
    {
        yield return Click(Point(Find<Button>("Direct Connect")));
        var address = Find<InputField>("Server Address");
        yield return Click(Point(address));
        Assert.That(address.isFocused, Is.True);
        foreach (char character in destination)
            address.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
        Assert.That(address.text, Is.EqualTo(destination));
        yield return Click(Point(Find<Button>("Join Address")));
    }

    [UnityTest]
    public IEnumerator LobbyControlsRespondAcrossTheirVisibleRegions()
    {
        yield return LoadMenu(5);
        yield return Click(Point(Find<Button>("Multiplayer")));
        yield return new WaitForSecondsRealtime(0.9f);
        Assert.That(GameObject.Find("Multiplayer Lobby"), Is.Not.Null, "Multiplayer opens the lobby in Menu.");
        string expectedRoom = System.Environment.GetEnvironmentVariable("COIN_MENU_TEST_ROOM");
        if (expectedRoom != null)
            yield return CheckRoomFixture(expectedRoom);

        foreach (var title in new[] { Find<Text>("Title First Line"), Find<Text>("Title Second Line") })
            foreach (char character in title.text)
                Assert.That(title.font.HasCharacter(character), Is.True, $"Missing headline glyph {character}");

        var refresh = Find<Button>("Refresh");
        Assert.That(GameObject.Find("Join Server"), Is.Null);
        var direct = Find<Button>("Direct Connect");
        var create = Find<Button>("Create Server");
        yield return CheckControl(refresh, Point(refresh), Point(refresh));
        yield return Click(Point(direct));
        Assert.That(GameObject.Find("Direct Dialog"), Is.Not.Null);
        Assert.That(direct.IsInteractable(), Is.False);
        var address = Find<InputField>("Server Address");
        address.text = "300.2.3.4:0";
        yield return Click(Point(Find<Button>("Join Address")));
        Assert.That(Find<Text>("Address Error").text, Does.Contain("端口"));
        yield return Click(Point(Find<Button>("Cancel")));
        Assert.That(direct.IsInteractable(), Is.True);

        yield return Click(Point(create));
        Assert.That(Find<Text>("Capacity").text, Is.EqualTo("4"));
        Assert.That(GameObject.Find("Create Password"), Is.Null);
        yield return Click(Point(Find<Button>("Lock Room")));
        Assert.That(Find<InputField>("Create Password").contentType, Is.EqualTo(InputField.ContentType.Password));
        yield return Click(Point(Find<Button>("Cancel")));

        var lan = Find<Button>("LAN");
        var back = Find<Button>("Back");
        foreach (var control in new[] { lan, back })
        {
            var highlight = control.transform.Find("Highlight").GetComponent<Image>();
            yield return Move(Point(control));
            Assert.That(highlight.enabled, Is.True, control.name);
            yield return Move(Point(control), true);
            yield return new WaitForSecondsRealtime(0.11f);
            Assert.That(highlight.transform.localScale.x, Is.LessThan(0.99f), control.name);
            yield return Move(Outside, true);
            yield return new WaitForSecondsRealtime(0.14f);
            Assert.That(highlight.enabled, Is.False, control.name);
            Assert.That(highlight.transform.localScale.x, Is.EqualTo(1).Within(0.005f), control.name);
            yield return Move(Outside);
        }

        yield return Click(Point(lan));
        var search = Find<InputField>("Search");
        yield return Click(Point(search));
        Assert.That(search.isFocused, Is.True);
        // uGUI reads text edits as IMGUI key events. Focus above still comes through the UI input module.
        foreach (char character in "Dev")
            search.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
        yield return null;
        Assert.That(search.text, Is.EqualTo("Dev"));
        yield return Click(Point(refresh));
        Assert.That(search.text, Is.EqualTo("Dev"));
        if (expectedRoom != null)
        {
            Assert.That(GameObject.Find("Empty List"), Is.Not.Null, "The search excludes the fixture.");
            search.text = "";
            yield return CheckRoomFixture(expectedRoom);
        }
        yield return Click(Point(back));
        yield return new WaitForSecondsRealtime(0.9f);
        Assert.That(GameObject.Find("Multiplayer Lobby"), Is.Null);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(Find<Button>("Multiplayer").gameObject));
    }

    private static IEnumerator CheckRoomFixture(string expectedRoom)
    {
        var rooms = Find<RectTransform>("Rooms");
        if (expectedRoom == "empty")
        {
            yield return new WaitForSecondsRealtime(1.2f);
            Assert.That(rooms.Cast<Transform>().Any(row => row.gameObject.activeInHierarchy), Is.False);
            Assert.That(GameObject.Find("Empty List"), Is.Not.Null);
            yield break;
        }

        Transform room = null;
        double deadline = Time.realtimeSinceStartupAsDouble + 8;
        yield return new WaitUntil(() =>
        {
            room = rooms.Cast<Transform>().FirstOrDefault(row => row.gameObject.activeInHierarchy &&
                row.Find("Visual/Name").GetComponent<Text>().text == expectedRoom);
            return room != null || Time.realtimeSinceStartupAsDouble >= deadline;
        });
        Assert.That(room, Is.Not.Null, "The external locked room must be discovered.");

        var icons = new[] { "Lock", "Status Dot", "Join Arrow" }
            .Select(name => room.Find("Visual/" + name).GetComponent<CanvasRenderer>()).ToArray();
        Canvas.ForceUpdateCanvases();
        Assert.That(icons.All(icon => icon != null && !icon.cull), Is.True, "All icons render within the viewport.");
        var rowRect = (RectTransform)room;
        Vector2 initialPosition = rowRect.anchoredPosition;
        try
        {
            rowRect.anchoredPosition += Vector2.down * rooms.rect.height;
            Canvas.ForceUpdateCanvases();
            Assert.That(icons.All(icon => icon.cull), Is.True, "The viewport clips all icons outside its bounds.");
        }
        finally
        {
            rowRect.anchoredPosition = initialPosition;
            Canvas.ForceUpdateCanvases();
        }
        Assert.That(icons.All(icon => !icon.cull), Is.True, "All icons render again after moving back into view.");
    }

    private IEnumerator SeeModelTransition(int initialModel, string modelName, bool duringExit = false)
    {
        yield return LoadMenu(initialModel);
        var stage = GameObject.Find("Showcase").transform;
        var spin = stage.Find("Spin");
        var model = VisibleModel(spin);
        Assert.That(model.name, Is.EqualTo(modelName));

        if (duringExit)
        {
            float homeX = stage.position.x;
            double deadline = Time.unscaledTimeAsDouble + 21;
            yield return new WaitUntil(() => stage.position.x >= homeX + 1f || Time.unscaledTimeAsDouble > deadline);
            Assert.That(stage.position.x, Is.GreaterThan(homeX), "Click while the carousel is sliding out.");
            Assert.That(VisibleModel(spin), Is.EqualTo(model));
        }
        else
        {
            yield return new WaitForSecondsRealtime(0.32f);
        }

        var multiplayer = Find<Button>("Multiplayer");
        var clickPose = (position: Vector3.zero, rotation: Quaternion.identity, scale: Vector3.zero);
        multiplayer.onClick.AddListener(() => clickPose = (stage.position, spin.localRotation, stage.localScale));
        yield return Move(Point(multiplayer), true);
        Vector3 positionBeforeClick = stage.position;
        Quaternion rotationBeforeClick = spin.localRotation;
        yield return Move(Point(multiplayer));
        Assert.That(Vector3.Distance(clickPose.position, positionBeforeClick), Is.LessThan(0.025f),
            "The frame which takes over the model preserves the previous rendered position.");
        Assert.That(Quaternion.Angle(clickPose.rotation, rotationBeforeClick), Is.LessThan(1));
        Assert.That(clickPose.scale, Is.EqualTo(Vector3.one));
        Assert.That(GameObject.Find("Multiplayer Lobby"), Is.Not.Null, "Multiplayer opens the lobby in Menu.");

        var lobby = Find<CanvasGroup>("Multiplayer Lobby");
        var startup = multiplayer.GetComponentInParent<CanvasGroup>();
        Assert.That(lobby.blocksRaycasts, Is.False);
        Assert.That(startup.blocksRaycasts, Is.False);
        yield return new WaitForSecondsRealtime(0.23f);
        Assert.That(lobby.alpha, Is.InRange(0.01f, 0.99f));
        Assert.That(startup.alpha, Is.InRange(0.01f, 0.99f));
        Assert.That(stage.position.x, Is.GreaterThan(clickPose.position.x));
        Assert.That(stage.localScale.x, Is.LessThan(clickPose.scale.x));
        Assert.That(VisibleModel(spin), Is.EqualTo(model));

        yield return new WaitForSecondsRealtime(0.65f);
        Assert.That(lobby.blocksRaycasts, Is.True);
        Assert.That(multiplayer.gameObject.activeInHierarchy, Is.False);
        var viewport = Camera.main.WorldToViewportPoint(stage.position);
        Assert.That(viewport.x, Is.GreaterThan(0.75f));
        Assert.That(viewport.y, Is.GreaterThan(0.73f));
        Assert.That(VisibleModel(spin), Is.EqualTo(model));

        Vector3 lobbyPosition = stage.position;
        Quaternion lobbyRotation = spin.localRotation;
        Assert.That(Quaternion.Angle(clickPose.rotation, lobbyRotation), Is.GreaterThan(4f));
        yield return new WaitForSecondsRealtime(0.32f);
        Assert.That(stage.position, Is.EqualTo(lobbyPosition));
        Assert.That(Quaternion.Angle(lobbyRotation, spin.localRotation), Is.LessThan(0.1f));
        yield return Click(Point(Find<Button>("Back")));
        yield return new WaitUntil(() => startup.blocksRaycasts);
        yield return null;
        Assert.That(VisibleModel(spin), Is.EqualTo(model));
        Assert.That(Vector3.Distance(stage.position, clickPose.position), Is.LessThan(0.04f));
        Assert.That(stage.localScale, Is.EqualTo(clickPose.scale));
        Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Menu"));
    }

    private IEnumerator LoadMenu(int modelIndex)
    {
        Assert.That(Application.isPlaying, Is.True);
        int seed = 0;
        for (;; seed++)
        {
            Random.InitState(seed);
            if (Random.Range(0, 6) == modelIndex)
                break;
        }

        void SeedShowcase(Scene scene, LoadSceneMode mode) => Random.InitState(seed);
        SceneManager.sceneLoaded += SeedShowcase;
        try
        {
            yield return SceneManager.LoadSceneAsync(0);
        }
        finally
        {
            SceneManager.sceneLoaded -= SeedShowcase;
        }

        Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Menu"));
        yield return null;
        Canvas.ForceUpdateCanvases();
    }

    private IEnumerator CheckControl(Button control, Vector2 first, Vector2 second)
    {
        int clicks = 0;
        void CountClick() => clicks++;
        control.onClick.AddListener(CountClick);
        try
        {
            var visual = control.transform.Find("Visual");
            yield return Move(first);
            yield return new WaitForSecondsRealtime(0.14f);
            Assert.That(visual.localScale.x, Is.GreaterThan(1.005f), control.name);
            yield return Move(first, true);
            yield return new WaitForSecondsRealtime(0.11f);
            Assert.That(visual.localScale.x, Is.LessThan(0.99f), control.name);
            yield return Move(first);
            yield return new WaitForSecondsRealtime(0.14f);
            Assert.That(clicks, Is.EqualTo(1), control.name);
            Assert.That(visual.localScale.x, Is.GreaterThan(1.005f), control.name);

            yield return Move(second, true);
            yield return new WaitForSecondsRealtime(0.11f);
            Assert.That(visual.localScale.x, Is.LessThan(0.99f), control.name);
            yield return Move(Outside, true);
            yield return new WaitForSecondsRealtime(0.14f);
            Assert.That(visual.localScale.x, Is.EqualTo(1f).Within(0.005f), control.name);
            yield return Move(Outside);
            Assert.That(clicks, Is.EqualTo(1), control.name);
            yield return Click(second);
            Assert.That(clicks, Is.EqualTo(2), control.name);
        }
        finally
        {
            control.onClick.RemoveListener(CountClick);
        }
    }

    private static Transform VisibleModel(Transform spin) =>
        spin.Cast<Transform>().Single(model => model.gameObject.activeSelf);

    private static T Find<T>(string name) where T : Component
    {
        var target = GameObject.Find(name);
        Assert.That(target, Is.Not.Null, name);
        return target.GetComponent<T>();
    }

    private static Vector2 Point(Component component, Vector2? normalized = null)
    {
        var rect = (RectTransform)component.transform;
        var point = rect.rect.min + Vector2.Scale(rect.rect.size, normalized ?? Vector2.one * 0.5f);
        return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(point));
    }

    private IEnumerator Click(Vector2 position)
    {
        yield return Move(position, true);
        yield return Move(position);
    }

    private IEnumerator Move(Vector2 position, bool down = false)
    {
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position, buttons = down ? (ushort)1 : (ushort)0 });
        yield return null;
    }
}
