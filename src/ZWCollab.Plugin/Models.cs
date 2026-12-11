using System;
using System.Collections.Generic;

namespace ZWCollab
{
    public class LocksModel
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, LockEntry> Locks { get; set; } = new Dictionary<string, LockEntry>();
        public Dictionary<string, List<ReaderEntry>> Readers { get; set; } = new Dictionary<string, List<ReaderEntry>>();
    }

    public class LockEntry
    {
        public string Document { get; set; }
        public string Mode { get; set; }
        public string Token { get; set; }
        public string User { get; set; }
        public string Machine { get; set; }
        public int Pid { get; set; }
        public DateTime Acquired { get; set; }
        public DateTime Heartbeat { get; set; }
        public DateTime Expires { get; set; }
        public string Note { get; set; }
    }

    public class ReaderEntry
    {
        public string User { get; set; }
        public string Machine { get; set; }
        public DateTime Since { get; set; }
    }
}
