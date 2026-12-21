using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

// The mount supplies markers for the currently selected Frostbite layout.
// Keep the addon dormant when the host is playing another map.
public sealed class Conquest : GameObjectSystem, Global.IPlayerEvents
{
    const string Title = "Battlefield 3 - Alpha 0.0.1";
    const int Tickets = 100;
    const float CaptureRadius = 15 * 39.37008f;
    readonly Dictionary<PlayerData,int> teams = new();
    readonly List<Transform>[] bases = { new(), new() };
    readonly int[] lives = { Tickets, Tickets };
    readonly List<Flag> flags = new();
    float nextTick, restart;
    int ticks;
    bool deathmatch;

    sealed class Flag
    {
        public Vector3 Position;
        public int Owner = -1;
        public int Progress;
        public string Label;
    }

    public Conquest(Scene scene) : base(scene)
    {
        Listen(GameObjectSystem.Stage.StartUpdate,0,Tick,"Conquest");
    }

    bool Setup()
    {
        if (!Networking.IsHost) return false;
        if (deathmatch || flags.Count > 0) return true;
        var markers = Scene.GetAllObjects(true).Where(o => o.Tags.Has("bf3_objective")).ToArray();
        var spawns = Scene.GetAllComponents<SpawnPoint>().Where(x=>x.GameObject.Active).ToArray();
        var tdm = spawns.Any(x=>x.Tags.Has("bf3_tdm"));
        if (!tdm && markers.Length == 0) return false;
        foreach (var list in bases) list.Clear();
        foreach (var spawn in spawns)
            for (int team=0;team<bases.Length;team++)
                if (spawn.Tags.Has($"bf3_team_{team+1}")) bases[team].Add(spawn.WorldTransform);
        if (tdm && bases.Any(list => list.Count==0))
        {
            // BF3 also supplies shared respawn points on deathmatch maps.
            foreach (var list in bases)
            {
                list.Clear();
                foreach (var spawn in spawns)
                    if (spawn.Tags.Has("bf3_tdm")) list.Add(spawn.WorldTransform);
            }
        }
        if (bases.Any(list => list.Count==0)) return false;
        if (tdm)
        {
            deathmatch=true;
            Log.Info($"{Title} Team Deathmatch, {spawns.Length} spawns, first to {Tickets} kills");
            return true;
        }
        var origin = bases[0][0].Position;
        foreach (var marker in markers.OrderBy(m => (m.WorldPosition-origin).LengthSquared))
            flags.Add(new Flag { Position=marker.WorldPosition, Label=((char)('A'+flags.Count)).ToString() });
        Log.Info($"{Title} loaded {flags.Count} objectives");
        return true;
    }

    int Team(PlayerData player)
    {
        if (!teams.TryGetValue(player,out int team))
        {
            int balance = teams.Where(p=>p.Key.IsValid()).Sum(p=>p.Value==0 ? 1 : -1);
            teams[player]=team=balance>0 ? 1 : 0;
        }
        return team;
    }

    static string Side(int team) => team==0 ? "Blue" : team==1 ? "Red" : "Neutral";

    [Rpc.Broadcast(NetFlags.HostOnly)]
    void Announce(string text) => Sandbox.Platform.Chat.AddText(text);

    void Global.IPlayerEvents.OnPlayerRespawning(PlayerRespawnEvent e)
    {
        if (!Setup()) return;
        var list = bases[Team(e.PlayerData)];
        if (!deathmatch)
        {
            e.SpawnLocation = list[Game.Random.Int(0,list.Count-1)];
            return;
        }
        var center=Vector3.Zero;
        foreach (var point in list) center+=point.Position;
        center/=list.Count;
        var others=Scene.GetAllComponents<Player>().Where(p=>p.Health>0 && p.PlayerData!=e.PlayerData).ToArray();
        float best=float.NegativeInfinity;
        int valid=0;
        foreach (var point in list)
        {
            var pos=point.Position;
            var floor=Scene.Trace.Ray(pos+Vector3.Up*16,pos-Vector3.Up*36).WithoutTags("trigger","water","player").Run();
            if (!floor.Hit || floor.StartedSolid || floor.Normal.z<0.7f) continue;
            var feet=floor.EndPosition+Vector3.Up*2;
            var head=Scene.Trace.Ray(feet,feet+Vector3.Up*74).WithoutTags("trigger","water").Run();
            if (head.Hit || head.StartedSolid) continue;
            valid++;
            float score=-(feet-center).LengthSquared;
            if (others.Length>0)
            {
                score=float.PositiveInfinity;
                foreach (var other in others)
                    score=Math.Min(score,(feet-other.WorldPosition).LengthSquared);
            }
            if (score<=best) continue;
            best=score;
            e.SpawnLocation=new Transform(feet,point.Rotation);
        }
        Log.Info($"TDM grounded spawns {valid}/{list.Count}");
    }

    void Global.IPlayerEvents.OnPlayerLoadout(PlayerLoadoutEvent e)
    {
        if (!Setup()) return;
        var items = new List<GameObject>();
        foreach (var path in new string[] { /* installed weapons */ })
        {
            var prefab = GameObject.GetPrefab(path);
            if (prefab != null) items.Add(prefab);
        }
        if (items.Count>0) e.Items = items;
    }

    void Global.IPlayerEvents.OnPlayerSpawned(Player player)
    {
        if (!Setup()) return;
        int team=Team(player.PlayerData);
        player.GameObject.Tags.Add(team==0 ? "blue" : "red");
        var rule = deathmatch ? $"Team Deathmatch, first to {Tickets} kills" : "Capture flags";
        Announce($"{player.GameObject.Name} joined {Side(team)}. {rule}. Report issues in chat.");
    }

    void Global.IPlayerEvents.OnPlayerDied(Player player,PlayerDiedParams args)
    {
        if (!Networking.IsHost || restart!=0 || !player.PlayerData.IsValid()) return;
        if (deathmatch)
        {
            var killer=args.Instigator?.GetComponent<Player>();
            if (killer==null || !killer.PlayerData.IsValid()) return;
            int side=Team(killer.PlayerData);
            if (side==Team(player.PlayerData) || lives.Min()<=0) return;
            lives[1-side]--;
            Announce($"Blue {Tickets-lives[1]} · Red {Tickets-lives[0]}");
        }
        else if (flags.Count>0) lives[Team(player.PlayerData)]--;
    }

    void Tick()
    {
        if (!Networking.IsHost || Time.Now<nextTick) return;
        nextTick=Time.Now+1;
        if (!Setup()) return;
        if (restart>0)
        {
            if (Time.Now<restart) return;
            restart=0;
            lives[0]=lives[1]=Tickets;
            foreach (var f in flags) { f.Owner=-1; f.Progress=0; }
            Announce(deathmatch ? "New Team Deathmatch round" : "New Conquest round");
        }
        var players = Scene.GetAllComponents<Player>().Where(p=>p.Health>0 && p.PlayerData.IsValid()).ToArray();
        foreach (var f in flags)
        {
            int present=0;
            foreach (var p in players)
                if ((p.WorldPosition-f.Position).LengthSquared <= CaptureRadius*CaptureRadius)
                    present |= 1 << Team(p.PlayerData);
            if (present is not (1 or 2)) continue;
            int side=present-1;
            f.Progress=Math.Clamp(f.Progress+(side==0 ? 1 : -1),-10,10);
            var owner=f.Progress switch {10=>0,-10=>1,0=>-1,_=>f.Owner};
            if (owner==f.Owner) continue;
            f.Owner=owner;
            Announce($"Objective {f.Label} · {Side(owner)}");
        }
        if (!deathmatch && ++ticks%5==0 && players.Length>0)
        {
            int advantage=flags.Sum(f=>f.Owner==0 ? 1 : f.Owner==1 ? -1 : 0);
            if (advantage!=0) lives[advantage>0 ? 1 : 0]--;
            if (ticks%30==0) Announce($"Blue {lives[0]} · Red {lives[1]} · "+string.Join("  ",flags.Select(f=>$"{f.Label} {Side(f.Owner)}")));
        }
        if (lives.Min()<=0)
        {
            Announce((lives[0]==lives[1] ? "Draw" : Side(lives[0]>lives[1]?0:1)+" wins")+". Next round in 15 seconds.");
            restart=Time.Now+15;
        }
    }
}
