using System;
using System.Collections.Generic;

namespace DogfightThreatAI.Core.Session
{
    /// <summary>一场会话的成员、准备与房主规则，不依赖网络库或 Unity。</summary>
    public sealed class RoomSession
    {
        // 切场景和重连时只替换连接编号，房间内编号、准备和选机都跟随成员。
        private sealed class Member
        {
            public int Connection;
            public int Number;
            public int BattleSeat;
            public byte Aircraft;
            public bool Ready;
        }

        private readonly List<Member> members = new List<Member>();
        private int nextMemberNumber;

        public int? Owner => members.Count == 0 ? (int?)null : members[0].Connection;
        public int Count => members.Count;
        public int ReadyCount { get; private set; }

        private Member Find(int connection)
        {
            foreach (var entry in members)
            {
                if (entry.Connection == connection)
                {
                    return entry;
                }
            }
            return null;
        }

        public bool IsReady(int member) => Find(member)?.Ready == true;
        public bool Contains(int member) => Find(member) != null;

        public bool TryGetMemberNumber(int member, out int number)
        {
            var entry = Find(member);
            number = entry?.Number ?? 0;
            return entry != null;
        }

        public bool TryGetAircraft(int member, out byte aircraft)
        {
            var entry = Find(member);
            aircraft = entry?.Aircraft ?? 0;
            return entry != null;
        }

        // 可选机型由外部目录校验，房间只负责准备后的锁定。
        public bool SelectAircraft(int member, byte aircraft)
        {
            var entry = Find(member);
            if (entry == null || entry.Ready)
            {
                return false;
            }
            entry.Aircraft = aircraft;
            return true;
        }

        public bool IsOwner(int member)
        {
            return Owner == member;
        }

        public bool Join(int member, byte aircraft = default)
        {
            if (Contains(member))
            {
                return false;
            }
            members.Add(new Member { Connection = member, Number = ++nextMemberNumber, Aircraft = aircraft });
            return true;
        }

        public void Leave(int member)
        {
            var entry = Find(member);
            if (entry == null)
            {
                return;
            }
            members.Remove(entry);
            if (entry.Ready)
            {
                ReadyCount--;
            }
            if (members.Count == 0)
            {
                nextMemberNumber = 0;
            }
        }

        public void TransferOwner(Func<int, bool> canOwn)
        {
            int index = members.FindIndex(member => canOwn(member.Connection));
            if (index <= 0)
            {
                return;
            }
            var owner = members[index];
            members.RemoveAt(index);
            members.Insert(0, owner);
        }

        public bool Reconnect(int previous, int current)
        {
            var entry = Find(previous);
            if (entry == null || (previous != current && Contains(current)))
            {
                return false;
            }
            entry.Connection = current;
            return true;
        }

        public bool SetReady(int member, bool ready)
        {
            var entry = Find(member);
            if (entry == null)
            {
                return false;
            }
            if (entry.Ready != ready)
            {
                entry.Ready = ready;
                ReadyCount += ready ? 1 : -1;
            }
            return true;
        }

        public bool CanStart(int requester, int minimumPlayers)
        {
            return minimumPlayers > 0 && IsOwner(requester) && Count >= minimumPlayers && ReadyCount == Count;
        }

        public int BattleSeatCount { get; private set; }

        // 只在开局排序一次。房主移交和重连不会改变席位，离场也不会让其余成员前移。
        public void BeginBattle()
        {
            var ordered = new List<Member>(members);
            ordered.Sort((a, b) => a.Connection.CompareTo(b.Connection));
            BattleSeatCount = ordered.Count;
            for (int i = 0; i < ordered.Count; i++)
            {
                ordered[i].BattleSeat = i + 1;
            }
        }

        public int BattleSeatOf(int connection) => Find(connection)?.BattleSeat ?? 0;

        public bool TryGetBattleConnection(int seat, out int connection)
        {
            foreach (var entry in members)
            {
                if (seat > 0 && entry.BattleSeat == seat)
                {
                    connection = entry.Connection;
                    return true;
                }
            }
            connection = default;
            return false;
        }

        public void EndBattle()
        {
            foreach (var entry in members)
            {
                entry.BattleSeat = 0;
            }
            BattleSeatCount = 0;
            ResetReady();
        }

        public void ResetReady()
        {
            foreach (var entry in members)
            {
                entry.Ready = false;
            }
            ReadyCount = 0;
        }

        public void Clear()
        {
            members.Clear();
            BattleSeatCount = 0;
            ReadyCount = 0;
            nextMemberNumber = 0;
        }
    }
}
