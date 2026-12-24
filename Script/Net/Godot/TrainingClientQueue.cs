using System;
using System.Linq;
using Script.IO;
using Script.Net.Account;
using Script.Net.Lobby;
using GFile = Godot.FileAccess;
using Godot;

namespace Script.Net.Godot
{
    // Default off, explicit opt-in. Queue is bound to the original authenticated account.
    internal static class TrainingClientQueue
    {
        internal const string SecureUrl = "wss://120.76.248.92:8443/ws";
        private static bool Official => OnlineClientPrefs.LastHost == OnlineDefaults.Host && OnlineClientPrefs.LastPort == OnlineDefaults.Port;
        internal static bool Enabled
        {
            get { OnlineClientPrefs.EnsureLoaded(); return OnlineClientPrefs.TrainingOptIn && OnlineClientPrefs.AccountBound && Official; }
        }
        private static string Folder(string owner) => "user://training-pending/" + owner;
        private static bool OwnerValid(string owner) => owner?.Length==14 && owner.StartsWith("a-",StringComparison.Ordinal) && owner.Skip(2).All(TrainingRecordStore.Hex);
        private static string[] Pending(string owner) => !OwnerValid(owner) || !DirAccess.DirExistsAbsolute(Folder(owner))
            ? Array.Empty<string>() : DirAccess.GetFilesAt(Folder(owner)).Where(x => x.EndsWith(".jsonl.gz",StringComparison.Ordinal))
              .Select(x=>Folder(owner)+"/"+x).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        private static long Size(string path)
        {
            using var file=GFile.Open(path,GFile.ModeFlags.Read);
            return file == null ? -1 : (long)file.GetLength();
        }
        internal static bool Persist(string owner,string id,byte[] bytes)
        {
            if (!OwnerValid(owner) || !TrainingRecordStore.ValidId(id) || bytes == null || bytes.Length > TrainingRecordStore.MaxCompressed) return false;
            string tmp=null;
            try
            {
                var path=Folder(owner);
                if (DirAccess.MakeDirRecursiveAbsolute(path)!=Error.Ok && !DirAccess.DirExistsAbsolute(path)) return false;
                var files=Pending(owner);
                if (files.Length >= 40 || files.Sum(x=>Math.Max(0,Size(x))) + bytes.Length > 64L*1024*1024) return false;
                string target=path+"/"+id+".jsonl.gz";
                if (GFile.FileExists(target)) return false;
                tmp=target+".tmp";
                using (var file=GFile.Open(tmp,GFile.ModeFlags.Write))
                {
                    if (file==null) return false;
                    file.StoreBuffer(bytes);
                    file.Flush();
                    if (file.GetError()!=Error.Ok) return false;
                }
                if (DirAccess.RenameAbsolute(tmp,target)!=Error.Ok) return false;
                tmp=null;
                DeckListLoader.FlushWebUserFs();
                return true;
            }
            catch { return false; }
            finally { if (tmp!=null) try { DirAccess.RemoveAbsolute(tmp); } catch { } }
        }

        internal static TrainingTrace Open(RoomSession room,bool seat1IsBot,bool seat2IsBot,string difficulty,string mode)
        {
            if (!Enabled) return null;
            string owner=OnlineClientPrefs.TrainingOwner;
            if (!OwnerValid(owner)) return null;
            return TrainingTrace.Local(room,seat1IsBot,seat2IsBot,difficulty,mode,(id,bytes) =>
            {
                if (!Enabled || OnlineClientPrefs.TrainingOwner!=owner) return;
                if (!Persist(owner,id,bytes)) GD.Print("[TrainingTrace] pending storage unavailable");
            });
        }

        internal static bool HasPending()
        {
            try { return Enabled && Pending(OnlineClientPrefs.TrainingOwner).Length>0; }
            catch { return false; }
        }
        internal static bool Acknowledge(string file)
        {
            try
            {
                if (!GFile.FileExists(file)) return true;
                if (DirAccess.RemoveAbsolute(file)!=Error.Ok) return false;
                DeckListLoader.FlushWebUserFs(); return true;
            }
            catch { return false; }
        }
        internal static bool Quarantine(string file)
        {
            if (file==null || DirAccess.RenameAbsolute(file,file+".invalid")!=Error.Ok) return false;
            DeckListLoader.FlushWebUserFs(); return true;
        }
        internal static string Next(ClientSession session,out string file)
        {
            file=null;
            if (!HasPending() || session==null || !session.IsConnected || !session.IsHelloAcked ||
                !session.TrainingSecureEndpoint || session.ChallengeOwner!=OnlineClientPrefs.TrainingOwner ||
                session.CurrentRoom!=null) return null;
            try
            {
                foreach (string candidate in Pending(session.ChallengeOwner))
                {
                    string id=candidate.Split('/').Last().Replace(".jsonl.gz","");
                    var size=Size(candidate);
                    if (!TrainingRecordStore.ValidId(id)||size<1||size>TrainingRecordStore.MaxCompressed)
                    { Quarantine(candidate); continue; }
                    byte[] bytes=GFile.GetFileAsBytes(candidate);
                    // Full decompression/schema validation is performed by the authenticated server.
                    // The custom Web runtime cannot reliably decode gzip on the calling thread.
                    if (!TrainingRecordStore.LooksLikeGzip(bytes)) { Quarantine(candidate); continue; }
                    string req=session.Send(new LobbyRequest { Kind=LobbyRequestKind.UploadTrainingRecord,
                        TrainingId=id,TrainingData=Convert.ToBase64String(bytes) });
                    if (req!=null) file=candidate;
                    return req;
                }
            }
            catch { }
            return null;
        }
    }
}