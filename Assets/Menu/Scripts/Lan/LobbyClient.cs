using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Coin.Menu.Lan
{
    internal enum JoinState { Idle, Connecting, Password, Admitted }

    internal sealed class LobbyClient : IDisposable
    {
        private const double DnsTimeoutSeconds = 5;
        private const string DnsFailure = "域名解析失败";

        private readonly JoinAdapters adapters;
        private readonly Func<string, Task<IPAddress[]>> resolveHost;
        private Task<IPAddress[]> pendingLookup;
        private ushort pendingPort;
        private ILanLink link;
        private JoinTarget target;
        private string ticket;
        private string nonce;
        private string salt;
        private bool hello;
        private double deadline;
        private int request;

        internal JoinState State { get; private set; }
        internal int MemberId { get; private set; }
        internal int PrematureLobbyMessages { get; private set; }
        internal LobbySnapshot Snapshot { get; private set; }
        internal event Action<JoinState, string> StateChanged;
        internal event Action<Message> Received;

        internal LobbyClient(JoinAdapters adapters, Func<string, Task<IPAddress[]>> resolveHost = null)
        {
            this.adapters = adapters;
            this.resolveHost = resolveHost ?? Dns.GetHostAddressesAsync;
        }

        internal bool Begin(JoinTarget destination, double now, string hostTicket = null) =>
            PrepareToJoin() && Open(destination, now, hostTicket);

        internal void BeginDirect(DirectJoinAddress address, double now)
        {
            if (!PrepareToJoin())
                return;
            if (address.Ipv4 != null)
            {
                Open(new JoinTarget(LanProtocol.Transport, $"{address.Ipv4}:{address.Port}"), now);
                return;
            }

            try
            {
                pendingLookup = resolveHost(address.Host);
            }
            catch (Exception error) when (error is ArgumentException || error is SocketException)
            {
                Change(JoinState.Idle, DnsFailure);
                return;
            }
            pendingPort = address.Port;
            deadline = now + DnsTimeoutSeconds;
            Change(JoinState.Connecting, "正在加入…");
        }

        private bool PrepareToJoin()
        {
            if (pendingLookup != null)
                Dispose();
            return State == JoinState.Idle;
        }

        private bool Open(JoinTarget destination, double now, string hostTicket = null)
        {
            target = destination;
            ticket = hostTicket;
            hello = false;
            request = 0;
            PrematureLobbyMessages = 0;
            try
            {
                link = adapters.Open(target);
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException ||
                e is System.Collections.Generic.KeyNotFoundException)
            {
                Change(JoinState.Idle, "无法连接服务器");
                return false;
            }
            deadline = now + 8;
            Debug.Log($"[LAN client] joining adapter={target.Adapter} route={target.Route} discovered={target.RoomId != null}");
            if (State != JoinState.Connecting)
                Change(JoinState.Connecting, "正在加入…");
            return true;
        }

        internal void Poll(double now)
        {
            if (pendingLookup != null)
            {
                PollLookup(now);
                return;
            }
            var active = link;
            if (active == null)
                return;
            active.Poll();
            if (!hello && active.Connected && !active.Closed)
            {
                hello = true;
                if (!active.Send(new Message(MessageKind.Hello, target.RoomId, LanProtocol.Version) { extra = ticket }))
                {
                    Cancel("无法连接服务器");
                    return;
                }
            }

            while (ReferenceEquals(link, active) && active.Receive(out var message))
                Handle(message, now);

            if (!ReferenceEquals(link, active))
                return;
            if (active.Closed)
                Cancel(State == JoinState.Admitted ? "与服务器的连接已断开" : "无法连接服务器");
            else if (now >= deadline)
                Cancel("加入超时");
        }

        private void PollLookup(double now)
        {
            if (now >= deadline)
            {
                Cancel("域名解析超时");
                return;
            }

            // Only the task still owned by this client can open a link or change the UI.
            var lookup = pendingLookup;
            if (!lookup.IsCompleted)
                return;

            pendingLookup = null;
            if (lookup.Status != TaskStatus.RanToCompletion)
            {
                _ = lookup.Exception;
                Cancel(DnsFailure);
                return;
            }

            var ipv4 = Array.Find(lookup.Result, address => address.AddressFamily == AddressFamily.InterNetwork);
            if (ipv4 == null)
                Cancel("没有可用的 IPv4 地址");
            else
                Open(new JoinTarget(LanProtocol.Transport, $"{ipv4}:{pendingPort}"), now);
        }

        private void Handle(Message message, double now)
        {
            if (message.kind == MessageKind.Rejected || message.kind == MessageKind.Closed)
            {
                Cancel(message.text);
                return;
            }
            if (State != JoinState.Admitted)
            {
                if (message.kind == MessageKind.Challenge && Guid.TryParseExact(message.text, "N", out _) &&
                    !string.IsNullOrEmpty(message.extra) && message.extra.Length == 24)
                {
                    nonce = message.text;
                    salt = message.extra;
                    deadline = now + 22;
                    Debug.Log($"[LAN client] password challenge retry={message.number}");
                    Change(JoinState.Password, message.number > 0 ? "密码错误，请重试" : "此服务器需要密码");
                }
                else if (message.kind == MessageKind.Admitted && message.number > 0)
                {
                    MemberId = message.number;
                    deadline = double.PositiveInfinity;
                    Debug.Log($"[LAN client] admitted member={MemberId} preAdmissionLobby={PrematureLobbyMessages}");
                    Change(JoinState.Admitted, "");
                }
                else if (message.kind == MessageKind.Lobby || message.kind == MessageKind.Chat ||
                    message.kind == MessageKind.Notice || message.kind == MessageKind.TrialStarted ||
                    message.kind == MessageKind.TrialFrames || message.kind == MessageKind.TrialAborted)
                    PrematureLobbyMessages++;
                return;
            }

            if (message.kind == MessageKind.Lobby && message.lobby != null &&
                (Snapshot == null || message.lobby.revision > Snapshot.revision))
                Snapshot = message.lobby;
            Received?.Invoke(message);
        }

        internal void Submit(string password, double now)
        {
            if (State != JoinState.Password || string.IsNullOrEmpty(password) || password.Length > 64)
                return;
            try
            {
                if (link.Send(new Message(MessageKind.Password, LanProtocol.Proof(password, salt, nonce))))
                {
                    deadline = now + 8;
                    Change(JoinState.Connecting, "正在验证密码…");
                    return;
                }
            }
            catch (FormatException) { }
            Cancel("无法验证密码");
        }

        internal bool Request(MessageKind kind, int number = 0, string text = null) =>
            SendRequest(new Message(kind, text, number)) != 0;

        internal int SendRequest(Message message)
        {
            if (State != JoinState.Admitted)
                return 0;
            message.request = ++request;
            bool queued = link.Send(message);
            if (CoinTrialDiagnostics.Enabled && message.kind == MessageKind.Shoot)
                Debug.Log($"[coins client] send epoch={message.number} member={MemberId} id={message.request} " +
                    $"tick={message.text} queued={queued}");
            return queued ? message.request : 0;
        }

        internal void Cancel(string reason)
        {
            Dispose();
            Debug.Log($"[LAN client] returned reason={reason} preAdmissionLobby={PrematureLobbyMessages}");
            Change(JoinState.Idle, reason);
        }

        private void Change(JoinState state, string explanation)
        {
            State = state;
            StateChanged?.Invoke(state, explanation);
        }

        public void Dispose()
        {
            if (pendingLookup != null)
            {
                // The OS lookup may finish after cancellation. Observe faults without touching the client.
                _ = pendingLookup.ContinueWith(static lookup => { _ = lookup.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                pendingLookup = null;
            }
            link?.Dispose();
            link = null;
            MemberId = 0;
            Snapshot = null;
            State = JoinState.Idle;
            nonce = salt = ticket = null;
        }
    }
}
