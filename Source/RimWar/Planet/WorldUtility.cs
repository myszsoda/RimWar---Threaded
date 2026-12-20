using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using RimWar.History;
using Verse;
using UnityEngine;
using HarmonyLib;
using Verse.Noise;
using RimWar.Threading;

namespace RimWar.Planet
{
    public class WorldUtility
    {
        public IncidentParms parms = new IncidentParms();

        private static List<Pawn> tmpPawns = new List<Pawn>();

        private static WorldComponent_PowerTracker wcpt = null;

        // Do not scan literally everything, put some arbitrary limit
        public const int maxObjectsPerScan = 10;

        // Settlements (nearest by approximate distance) that GetClosestSettlementInRWDTo path-checks.
        private const int ClosestSettlementPathChecks = 3;

        public static WorldComponent_PowerTracker Get_WCPT()
        {
            if (wcpt != null)
            {
                return wcpt;
            }
            List<WorldComponent> components = Find.World.components;
            for (int i = 0; i < components.Count; i++)
            {
                WorldComponent_PowerTracker cp = components[i] as WorldComponent_PowerTracker;
                if (cp != null)
                {
                    return cp;
                    //wcpt = cp; // why does the world component get initialized twice?  this is leading to an empty world component and many manay bugs... for now, return the first component
                }
            }
            return wcpt;
        }

        // Live world objects. Game thread only: worker threads read Threading.WorldSnapshot instead.
        private static List<WorldObject> LiveWorldObjects
        {
            get
            {
                MainThread.Verify();
                return Find.WorldObjects.AllWorldObjects;
            }
        }

        public static RimWarData GetRimWarDataForFaction(Faction faction)
        {
            if (faction == null)
            {
                return null;
            }
            WorldComponent_PowerTracker wcpt = Get_WCPT();
            if (wcpt != null)
            {
                for (int j = 0; j < wcpt.RimWarData.Count; j++)
                {
                    RimWarData rwd = wcpt.RimWarData[j];
                    if (rwd.RimWarFaction != null && rwd.RandomKey == faction.randomKey)
                    {
                        return rwd;
                    }
                }
            }
            return null;
        }

        public static List<RimWarData> GetRimWarData()
        {
            WorldComponent_PowerTracker wcpt = Get_WCPT();
            if (wcpt != null)
            {
                return wcpt.RimWarData;
            }
            return null;
        }

        private static List<Faction> rimwarFactions = new List<Faction>();
        public static List<Faction> GetRimWarFactions(bool forceRelearn = false)
        {
            if ((rimwarFactions != null && rimwarFactions.Count != 0) && !forceRelearn)
            {
                return rimwarFactions;
            }
            rimwarFactions = new List<Faction>();
            rimwarFactions.Clear();
            foreach (Faction f in Find.FactionManager.AllFactionsInViewOrder)
            {
                foreach (RimWarData rwd in GetRimWarData())
                {
                    if (rwd.RimWarFaction == f)
                    {
                        rimwarFactions.Add(f);
                        break;
                    }
                }
            }
            return rimwarFactions;
        }

        public static void CreateRimWarSettlement(RimWarData rwd, WorldObject wo)
        {
            MainThread.Verify();
            if (rwd == null || !Find.FactionManager.AllFactions.Contains(rwd.RimWarFaction) || rwd.RimWarFaction.defeated)
            {
                return;
            }
            RimWarSettlementComp rwsc = wo.GetComponent<RimWarSettlementComp>();
            if (rwsc != null)
            {
                rwsc.RimWarPoints = Mathf.RoundToInt(WorldUtility.CalculateSettlementPoints(wo, wo.Faction) * Rand.Range(.5f, 1.5f));
                if (Find.TickManager.TicksGame > 20)
                {
                    RW_Letter let = RW_LetterMaker.Make_RWLetter(RimWarDefOf.RimWar_SettlementEvent);
                    let.Label = "RW_LetterSettlementEvent".Translate();
                    let.Text = "RW_LetterSettlementEventText".Translate(rwd.RimWarFaction, rwsc.RimWarPoints);
                    let.lookTargets = wo;
                    let.relatedFaction = rwd.RimWarFaction;
                    RW_LetterMaker.Archive_RWLetter(let);
                }
            }
            else
            {
                Log.Message("no rwsc found for " + wo.def.defName);
            }
        }

        public static void CreateRimWarSettlementWithPoints(RimWarData rwd, WorldObject wo, int points,
                                                            bool displayLetter = false, int pointDamage = 0)
        {
            MainThread.Verify();
            if (rwd == null || !Find.FactionManager.AllFactions.Contains(rwd.RimWarFaction) || rwd.RimWarFaction.defeated)
            {
                return;
            }
            RimWarSettlementComp rwsc = wo.GetComponent<RimWarSettlementComp>();
            if (rwsc != null)
            {
                rwsc.RimWarPoints = points;
                rwsc.PointDamage = pointDamage;
                if (Find.TickManager.TicksGame > 20 && displayLetter)
                {
                    RW_Letter let = RW_LetterMaker.Make_RWLetter(RimWarDefOf.RimWar_SettlementEvent);
                    let.Label = "RW_LetterSettlementEvent".Translate();
                    let.Text = "RW_LetterSettlementEventText".Translate(rwd.RimWarFaction, rwsc.RimWarPoints);
                    let.lookTargets = wo;
                    let.relatedFaction = rwd.RimWarFaction;
                    RW_LetterMaker.Archive_RWLetter(let);
                }
            }
        }

        public static void CreateSettlement(WarObject warObject, List<WorldObject> objectsHere, RimWarData rwd,
                                            PlanetTile tile, Faction faction)
        {
            MainThread.Verify();
            if (ValidForSettlement(warObject, objectsHere, rwd, tile, faction))
            {
                RimWorld.Planet.Settlement worldSettlement = SettleUtility.AddNewHome(tile, faction);
                if (warObject != null)
                {
                    CreateRimWarSettlement(rwd, worldSettlement);
                }
            }
            else
            {
                Settler settler = warObject as Settler;
                if (settler != null && settler.ParentSettlement != null && settler.ParentSettlement.Tile != tile)
                {
                    ConsolidatePoints reconstitute = new ConsolidatePoints(Mathf.RoundToInt(.6f * settler.RimWarPoints), Mathf.RoundToInt(Find.WorldGrid.TraversalDistanceBetween(settler.Tile, settler.ParentSettlement.Tile) * settler.TicksPerMove) + Find.TickManager.TicksGame);
                    settler.WarSettlementComp.SettlementPointGains.Add(reconstitute);
                }
            }
        }

        public static bool ValidForSettlement(WarObject warObject, List<WorldObject> objectsHere, RimWarData rwd,
                                              PlanetTile tile, Faction faction)
        {
            if (warObject == null || warObject.Destroyed || objectsHere == null || rwd == null || faction == null || faction.defeated)
            {
                return false;
            }
            for (int i = 0; i < objectsHere.Count; i++)
            {
                if (objectsHere[i].Tile == tile && !(objectsHere[i] is WarObject))
                {
                    return false;
                }
            }
            return true;
        }

        public static void ConvertSettlement(RimWorld.Planet.Settlement worldSettlement, RimWarData rwdFrom,
                                             RimWarData rwdTo, int points, int pointDamage = 0)
        {
            MainThread.Verify();
            PlanetTile tile = worldSettlement.Tile;
            if (worldSettlement != null && rwdFrom != null && rwdTo != null)
            {
                worldSettlement.Destroy();
                rwdFrom.rwdNextUpdateTick = Find.TickManager.TicksGame;
                Find.World.WorldUpdate();
                RimWorld.Planet.Settlement newSettlement = SettlementUtility.AddNewHome(tile, rwdTo.RimWarFaction, worldSettlement.def);
                CreateRimWarSettlementWithPoints(rwdTo, newSettlement, points, false, pointDamage);
                Find.World.WorldUpdate();
                if (rwdFrom.RimWarFaction.defeated || rwdFrom.WorldSettlements.Count <= 0)
                {
                    RemoveRWDFaction(rwdFrom);
                }
            }
        }

        public static void RemoveRWDFaction(RimWarData rwdFrom)
        {
            MainThread.Verify();
            for (int i = 0; i < Find.WorldObjects.AllWorldObjects.Count; i++)
            {
                WorldObject wo = Find.WorldObjects.AllWorldObjects[i];
                if (wo.Faction == rwdFrom.RimWarFaction)
                {
                    Find.WorldObjects.Remove(wo);
                }
            }
            WorldUtility.GetRimWarData().Remove(rwdFrom);
        }

        public static void CreateWarObject(int points, Faction faction, PlanetTile startingTile,
                                           PlanetTile destinationTile, WorldObjectDef type)
        {
            //Log.Message("creating war object");
            WarObject warObject = new WarObject();
            warObject = MakeWarObject(10, faction, startingTile, destinationTile, type, true);
            if (!warObject.pather.Moving && warObject.Tile != destinationTile)
            {
                warObject.pather.StartPath(destinationTile, true, true);
                warObject.pather.nextTileCostLeft /= 2f;
                warObject.tweener.ResetTweenedPosToRoot();
            }
        }

        private static WarObject MakeWarObject(int points, Faction faction, PlanetTile startingTile,
                                               PlanetTile destinationTile, WorldObjectDef type,
                                               bool addToWorldPawnsIfNotAlready)
        {
            MainThread.Verify();
            WarObject warObject = (WarObject)WorldObjectMaker.MakeWorldObject(RimWarDefOf.RW_WarObject);
            if (startingTile.Valid)
            {
                warObject.Tile = startingTile;
            }
            warObject.SetFaction(faction);
            if (startingTile.Valid)
            {
                Find.WorldObjects.Add(warObject);
            }
            warObject.Name = "default war object";
            warObject.SetUniqueId(Find.UniqueIDsManager.GetNextCaravanID());

            return warObject;
        }

        public static void CreateWarObjectOfType(WarObject warObject, int power, RimWarData rwd,
                                                 RimWorld.Planet.Settlement parentSettlement, PlanetTile startingTile,
                                                 WorldObject destination, WorldObjectDef worldDef,
                                                 PlanetTile destinationTile, bool _launched = false,
                                                 bool _interactable = true, int _pointDamage = 0)
        {
            if (warObject is Warband)
            {
                CreateWarband(power, rwd, parentSettlement, startingTile, destination, worldDef, _launched, _interactable, _pointDamage);
            }
            else if (warObject is Scout)
            {
                //Log.Message("creating scout from war object");
                CreateScout(power, rwd, parentSettlement, startingTile, destination, worldDef, _interactable, _pointDamage);
            }
            else if (warObject is Trader)
            {
                CreateTrader(power, rwd, parentSettlement, startingTile, destination, worldDef, _interactable, _pointDamage);
            }
            else if (warObject is Diplomat)
            {
                CreateDiplomat(power, rwd, parentSettlement, startingTile, destination, worldDef, _interactable);
            }
            else if (warObject is Settler)
            {
                if (!destinationTile.Valid)
                {
                    destinationTile = destination.Tile;
                }
                CreateSettler(power, rwd, parentSettlement, startingTile, destinationTile, worldDef, _interactable, _pointDamage);
            }
            else
            {
                Log.Warning("Attempted to create WarObject but object is not a known type.");
            }
        }

        private static void CreateWarband_Caravan(int power, Faction faction, PlanetTile startingTile,
                                                  PlanetTile destinationTile, IIncidentTarget target)
        {
            //Log.Message("generating warband");
            //Log.Message("storyteller threat points of target is " + StorytellerUtility.DefaultThreatPointsNow(target));
            Warband_Caravan warband = new Warband_Caravan();
            IncidentParms parms = new IncidentParms();
            PawnGroupKindDef combat = PawnGroupKindDefOf.Combat;
            parms.faction = faction;
            parms.generateFightersOnly = true;
            parms.raidArrivalMode = IncidentUtility.PawnsArrivalModeOrRandom(PawnsArrivalModeDefOf.EdgeWalkIn);
            parms.target = target;
            //parms = ResolveRaidStrategy(parms, combat);
            //parms.points = AdjustedRaidPoints((float)power, parms.raidArrivalMode, parms.raidStrategy, faction, combat);
            //Log.Message("adjusted points " + parms.points);
            PawnGroupMakerParms warbandPawnGroupMakerParms = IncidentParmsUtility.GetDefaultPawnGroupMakerParms(combat, parms);
            List<Pawn> warbandPawnList = PawnGroupMakerUtility.GeneratePawns(warbandPawnGroupMakerParms).ToList();
            if (warbandPawnList.Count == 0)
            {
                Log.Error("Tried to create a warband without points");
                return;
            }
            //for(int i = 0; i < warbandPawnList.Count; i++)
            //{
            //    warband.AddPawn(warbandPawnList[i], true);
            //    warbandPawnList[i].Notify_PassedToWorld();
            //}
            warband = MakeWarband_Caravan(warbandPawnList, faction, startingTile, true);
            warband.parms = parms;
            if (!warband.pather.Moving && warband.Tile != destinationTile)
            {
                warband.pather.StartPath(destinationTile, null, repathImmediately: true);
                warband.pather.nextTileCostLeft /= 2f;
                warband.tweener.ResetTweenedPosToRoot();
            }
            //Log.Message("end create warband");
        }

        private static Warband_Caravan MakeWarband_Caravan(List<Pawn> pawns, Faction faction, PlanetTile startingTile,
                                                           bool addToWorldPawnsIfNotAlready)
        {
            //Log.Message("making world object warband");
            tmpPawns.Clear();
            tmpPawns.AddRange(pawns);
            MainThread.Verify();
            Warband_Caravan warband = (Warband_Caravan)WorldObjectMaker.MakeWorldObject(RimWarDefOf.RW_Warband);
            if (startingTile >= 0)
            {
                warband.Tile = startingTile;
            }
            warband.SetFaction(faction);
            if (startingTile >= 0)
            {
                Find.WorldObjects.Add(warband);
            }
            for (int i = 0; i < tmpPawns.Count; i++)
            {
                Pawn pawn = tmpPawns[i];
                if (pawn.Dead)
                {
                    Log.Warning("Tried to form a caravan with a dead pawn " + pawn);
                }
                else
                {
                    //Log.Message("adding pawn " + pawn.LabelShort);
                    warband.AddPawn(pawn, addToWorldPawnsIfNotAlready);
                    if (addToWorldPawnsIfNotAlready && !pawn.IsWorldPawn())
                    {
                        Find.WorldPawns.PassToWorld(pawn);
                    }
                }
            }
            warband.Name = CaravanNameGenerator.GenerateCaravanName(warband);
            tmpPawns.Clear();
            warband.SetUniqueId(Find.UniqueIDsManager.GetNextCaravanID());

            return warband;
        }

        public static Warband CreateWarband(int power, RimWarData rwd, RimWorld.Planet.Settlement parentSettlement,
                                            PlanetTile startingTile, WorldObject destination, WorldObjectDef worldDef,
                                            bool _launched = false, bool _interactable = true, int pointDamage = 0)
        {
            //Log.Message("generating warband for " + rwd.RimWarFaction.Name + " from " + startingTile + " to " + destinationTile);
            try
            {
                Options.SettingsRef settingsRef = new Options.SettingsRef();
                Warband warband = new Warband();
                warband = MakeWarband(rwd.RimWarFaction, startingTile);
                warband.interactable = _interactable;
                warband.ParentSettlement = parentSettlement;
                warband.MovesAtNight = rwd.movesAtNight;
                warband.RimWarPoints = power;
                warband.PointDamage = pointDamage;
                warband.launched = _launched && settingsRef.allowDropPodRaids;
                warband.TicksPerMove = Mathf.RoundToInt((float)warband.TicksPerMove / settingsRef.objectMovementMultiplier);
                warband.DestinationTarget = destination;
                if (rwd.behavior == RimWarBehavior.Warmonger)
                {
                    warband.TicksPerMove = (int)(warband.TicksPerMove * .9f);
                }
                if (rwd.behavior == RimWarBehavior.Merchant)
                {
                    warband.TicksPerMove = (int)(warband.TicksPerMove * 1.1f);
                }
                if (_launched)
                {
                    warband.ArrivalAction();
                }
                else if (warband.Tile != destination.Tile)
                {
                    warband.pather.StartPath(destination.Tile, true);
                    warband.pather.nextTileCostLeft /= 2f;
                    warband.tweener.ResetTweenedPosToRoot();
                }
                return warband;
            }
            catch (NullReferenceException ex)
            {
                Log.Message("failed to create warband\n rwd: " + rwd + " parent " + parentSettlement + " start " + startingTile + " end " + destination + " def " + worldDef + "\n" + ex);
                return null;
            }

            //Log.Message("end create warband");
        }

        private static Warband MakeWarband(Faction faction, PlanetTile startingTile)
        {
            MainThread.Verify();
            Warband warband = (Warband)WorldObjectMaker.MakeWorldObject(RimWarDefOf.RW_Warband);
            if (startingTile.Valid)
            {
                warband.Tile = startingTile;
            }
            warband.SetFaction(faction);
            if (startingTile.Valid)
            {
                Find.WorldObjects.Add(warband);
            }
            warband.Name = "RW_WarbandName".Translate(faction.Name);
            warband.SetUniqueId(Find.UniqueIDsManager.GetNextCaravanID());
            return warband;
        }

        public static void CreateLaunchedWarband(int power, RimWarData rwd, RimWorld.Planet.Settlement parentSettlement,
                                                 PlanetTile startingTile, WorldObject destination,
                                                 WorldObjectDef worldDef)
        {
            //Log.Message("generating warband for " + rwd.RimWarFaction.Name + " from " + startingTile + " to " + destinationTile);
            try
            {
                LaunchedWarband warband = new LaunchedWarband();
                warband = MakeLaunchedWarband(rwd.RimWarFaction, startingTile);
                warband.ParentSettlement = parentSettlement;
                warband.RimWarPoints = power;

                if (warband.Tile != destination.Tile)
                {
                    warband.DestinationTarget = destination;
                    warband.destinationTile = destination.Tile;
                }
            }
            catch (NullReferenceException ex)
            {
                Log.Message("failed to create launched warband\n rwd: " + rwd + " parent " + parentSettlement + " start " + startingTile + " end " + destination.Tile + " def " + worldDef + "\n" + ex);
            }
            //Log.Message("end create warband");
        }

        private static LaunchedWarband MakeLaunchedWarband(Faction faction, PlanetTile startingTile)
        {
            MainThread.Verify();
            LaunchedWarband warband = (LaunchedWarband)WorldObjectMaker.MakeWorldObject(RimWarDefOf.RW_LaunchedWarband);
            if (startingTile.Valid)
            {
                warband.Tile = startingTile;
            }
            warband.SetFaction(faction);
            if (startingTile.Valid)
            {
                Find.WorldObjects.Add(warband);
            }
            warband.Name = "RW_WarbandName".Translate(faction.Name);
            warband.SetUniqueId(Find.UniqueIDsManager.GetNextCaravanID());
            return warband;
        }

        public static void CreateScout(int power, RimWarData rwd, RimWorld.Planet.Settlement parentSettlement,
                                       PlanetTile startingTile, WorldObject destination, WorldObjectDef worldDef,
                                       bool _interactable = true, int pointDamage = 0)
        {
            //Log.Message("generating scout for " + rwd.RimWarFaction.Name);
            //Log.Message(" from " + startingTile + " to " + destination.Label);
            try
            {
                Options.SettingsRef settingsRef = new Options.SettingsRef();
                Scout scout = new Scout();
                scout = MakeScout(rwd.RimWarFaction, startingTile);
                scout.interactable = _interactable;
                scout.ParentSettlement = parentSettlement;
                scout.MovesAtNight = rwd.movesAtNight;
                scout.RimWarPoints = power;
                scout.PointDamage = pointDamage;
                scout.DestinationTarget = destination;
                scout.TicksPerMove = Mathf.RoundToInt((float)scout.TicksPerMove / settingsRef.objectMovementMultiplier);
                if (rwd.behavior == RimWarBehavior.Expansionist)
                {
                    scout.TicksPerMove = (int)(scout.TicksPerMove * .8f);
                }
                else if (rwd.behavior == RimWarBehavior.Aggressive)
                {
                    scout.TicksPerMove = (int)(scout.TicksPerMove * .9f);
                }
                else if (rwd.behavior == RimWarBehavior.Warmonger)
                {
                    scout.TicksPerMove = (int)(scout.TicksPerMove * .9f);
                }
                if (!scout.pather.Moving && scout.Tile != destination.Tile)
                {
                    scout.pather.StartPath(destination.Tile, true);
                    scout.pather.nextTileCostLeft /= 2f;
                    scout.tweener.ResetTweenedPosToRoot();
                }
            }
            catch (NullReferenceException ex)
            {
                Log.Message("failed to create scout\n rwd: " + rwd + " parent " + parentSettlement + " start " + startingTile + " end " + destination + " def " + worldDef + "\n" + ex);
            }
            //Log.Message("end create scout");
        }

        private static Scout MakeScout(Faction faction, PlanetTile startingTile)
        {
            MainThread.Verify();
            Scout scout = (Scout)WorldObjectMaker.MakeWorldObject(RimWarDefOf.RW_Scout);
            if (startingTile.Valid)
            {
                scout.Tile = startingTile;
            }
            scout.SetFaction(faction);
            if (startingTile.Valid)
            {
                Find.WorldObjects.Add(scout);
            }
            scout.Name = "RW_ScoutName".Translate(faction.Name);
            scout.SetUniqueId(Find.UniqueIDsManager.GetNextCaravanID());
            return scout;
        }

        public static Trader CreateTrader(int power, RimWarData rwd, RimWorld.Planet.Settlement parentSettlement,
                                          PlanetTile startingTile, WorldObject destination, WorldObjectDef worldDef,
                                          bool _interactable = true, int pointDamage = 0)
        {
            //Log.Message("generating trader for " + rwd.RimWarFaction.Name + " from " + startingTile + " to " + destinationTile);
            try
            {
                Options.SettingsRef settingsRef = new Options.SettingsRef();
                Trader trader = new Trader();
                trader = MakeTrader(rwd.RimWarFaction, startingTile);
                trader.interactable = _interactable;
                trader.ParentSettlement = parentSettlement;
                trader.MovesAtNight = rwd.movesAtNight;
                trader.RimWarPoints = power;
                trader.PointDamage = pointDamage;
                trader.TicksPerMove = Mathf.RoundToInt((float)trader.TicksPerMove / settingsRef.objectMovementMultiplier);
                if (rwd.behavior == RimWarBehavior.Expansionist)
                {
                    trader.TicksPerMove = (int)(trader.TicksPerMove * .9f);
                }
                else if (rwd.behavior == RimWarBehavior.Merchant)
                {
                    trader.TicksPerMove = (int)(trader.TicksPerMove * .8f);
                }
                else if (rwd.behavior == RimWarBehavior.Warmonger)
                {
                    trader.TicksPerMove = (int)(trader.TicksPerMove * 1.2f);
                }
                if (!trader.pather.Moving && trader.Tile != destination.Tile)
                {
                    trader.pather.StartPath(destination.Tile, true);
                    trader.pather.nextTileCostLeft /= 2f;
                    trader.tweener.ResetTweenedPosToRoot();
                    trader.DestinationTarget = destination;
                }
                return trader;
            }
            catch (NullReferenceException ex)
            {
                Log.Message("failed to create trader\n rwd: " + rwd + " parent " + parentSettlement + " start " + startingTile + " end " + destination.Tile + " def " + worldDef + "\n" + ex);
            }
            return null;
            //Log.Message("end create trader");
        }

        private static Trader MakeTrader(Faction faction, PlanetTile startingTile)
        {
            MainThread.Verify();
            Trader trader = (Trader)WorldObjectMaker.MakeWorldObject(RimWarDefOf.RW_Trader);
            if (startingTile.Valid)
            {
                trader.Tile = startingTile;
            }
            trader.SetFaction(faction);
            if (startingTile.Valid)
            {
                Find.WorldObjects.Add(trader);
            }
            trader.Name = "RW_TraderName".Translate(faction.Name);
            trader.SetUniqueId(Find.UniqueIDsManager.GetNextCaravanID());
            return trader;
        }

        public static void CreateDiplomat(int power, RimWarData rwd, RimWorld.Planet.Settlement parentSettlement,
                                          PlanetTile startingTile, WorldObject destination, WorldObjectDef worldDef,
                                          bool _interactable = true)
        {
            //Log.Message("generating diplomat for " + rwd.RimWarFaction.Name + " from " + startingTile + " to " + destinationTile);
            Options.SettingsRef settingsRef = new Options.SettingsRef();
            Diplomat diplomat = new Diplomat();
            diplomat = MakeDiplomat(rwd.RimWarFaction, startingTile);
            diplomat.interactable = _interactable;
            diplomat.ParentSettlement = parentSettlement;
            diplomat.MovesAtNight = rwd.movesAtNight;
            diplomat.RimWarPoints = power;
            diplomat.TicksPerMove = Mathf.RoundToInt((float)diplomat.TicksPerMove / settingsRef.objectMovementMultiplier);
            if (rwd.behavior == RimWarBehavior.Expansionist)
            {
                diplomat.TicksPerMove = (int)(diplomat.TicksPerMove * .8f);
            }
            else if (rwd.behavior == RimWarBehavior.Merchant)
            {
                diplomat.TicksPerMove = (int)(diplomat.TicksPerMove * .9f);
            }
            else if (rwd.behavior == RimWarBehavior.Warmonger)
            {
                diplomat.TicksPerMove = (int)(diplomat.TicksPerMove * 1.2f);
            }
            if (!diplomat.pather.Moving && diplomat.Tile != destination.Tile)
            {
                diplomat.pather.StartPath(destination.Tile, true);
                diplomat.pather.nextTileCostLeft /= 2f;
                diplomat.tweener.ResetTweenedPosToRoot();
                diplomat.DestinationTarget = destination;
            }
            //Log.Message("end create diplomat");
        }

        private static Diplomat MakeDiplomat(Faction faction, PlanetTile startingTile)
        {
            MainThread.Verify();
            Diplomat diplomat = (Diplomat)WorldObjectMaker.MakeWorldObject(RimWarDefOf.RW_Diplomat);
            if (startingTile.Valid)
            {
                diplomat.Tile = startingTile;
            }
            diplomat.SetFaction(faction);
            if (startingTile.Valid)
            {
                Find.WorldObjects.Add(diplomat);
            }
            diplomat.Name = "RW_DiplomatName".Translate(faction.Name);
            diplomat.SetUniqueId(Find.UniqueIDsManager.GetNextCaravanID());
            return diplomat;
        }

        public static void CreateSettler(int power, RimWarData rwd, RimWorld.Planet.Settlement parentSettlement,
                                         PlanetTile startingTile, PlanetTile destinationTile, WorldObjectDef worldDef,
                                         bool _interactable = true, int pointDamage = 0)
        {
            //Log.Message("generating Settler for " + rwd.RimWarFaction.Name + " from " + startingTile + " to " + destinationTile);
            Options.SettingsRef settingsRef = new Options.SettingsRef();
            Settler settler = new Settler();
            settler = MakeSettler(rwd.RimWarFaction, startingTile);
            settler.interactable = _interactable;
            settler.ParentSettlement = parentSettlement;
            settler.MovesAtNight = rwd.movesAtNight;
            settler.RimWarPoints = power;
            settler.PointDamage = pointDamage;
            settler.DestinationTile = destinationTile;
            settler.TicksPerMove = Mathf.RoundToInt((float)settler.TicksPerMove / settingsRef.objectMovementMultiplier);
            if (rwd.behavior == RimWarBehavior.Expansionist)
            {
                settler.TicksPerMove = (int)(settler.TicksPerMove * .8f);
            }
            else if (rwd.behavior == RimWarBehavior.Merchant)
            {
                settler.TicksPerMove = (int)(settler.TicksPerMove * .9f);
            }
            else if (rwd.behavior == RimWarBehavior.Warmonger)
            {
                settler.TicksPerMove = (int)(settler.TicksPerMove * 1.2f);
            }
            if (!settler.pather.Moving && settler.Tile != destinationTile)
            {
                settler.pather.StartPath(destinationTile, true);
                settler.pather.nextTileCostLeft /= 2f;
                settler.tweener.ResetTweenedPosToRoot();
            }
            //Log.Message("end create settler");
        }

        private static Settler MakeSettler(Faction faction, PlanetTile startingTile)
        {
            MainThread.Verify();
            Settler settler = (Settler)WorldObjectMaker.MakeWorldObject(RimWarDefOf.RW_Settler);
            if (startingTile.Valid)
            {
                settler.Tile = startingTile;
            }
            settler.SetFaction(faction);
            if (startingTile.Valid)
            {
                Find.WorldObjects.Add(settler);
            }
            settler.Name = "RW_SettlerName".Translate(faction.Name);
            settler.SetUniqueId(Find.UniqueIDsManager.GetNextCaravanID());
            return settler;
        }

        public static int CalculateSettlementPoints(WorldObject worldObject, Faction faction)
        {
            if (faction != null)
            {
                int sum = 100;
                float techMultiplier = GetFactionTechLevelMultiplier(faction);
                sum = Mathf.RoundToInt(sum / techMultiplier);
                float biomeMultiplier = GetBiomeMultiplier(worldObject.Biome);
                sum = Mathf.RoundToInt(sum * biomeMultiplier);
                if (worldObject.def.defName == "City_Faction")
                {
                    sum = Mathf.RoundToInt(sum * 1.15f);
                }
                if (worldObject.def.defName == "City_Abandoned")
                {
                    sum = Mathf.RoundToInt(sum * .1f);
                }
                if (worldObject.def.defName == "City_Compromised")
                {
                    sum = Mathf.RoundToInt(sum * .4f);
                }
                if (worldObject.def.defName == "City_Citadel")
                {
                    sum = Mathf.RoundToInt(sum * 1.25f);
                }
                return Mathf.Clamp(sum, 100, 1000);
            }
            else
            {
                Log.Warning("Tried to calculate settlement points without a valid faction");
                return 0;
            }
        }

        public static int CalculateWarbandPointsForRaid(RimWarSettlementComp targetTown)
        {
            int pointsNeeded = 0;
            if (targetTown != null)
            {
                if (targetTown.parent.Faction == Faction.OfPlayerSilentFail)
                {
                    pointsNeeded = Mathf.RoundToInt(targetTown.RimWarPoints * 1.25f);
                }
                else
                {
                    pointsNeeded = Mathf.RoundToInt(targetTown.RimWarPoints);
                }
            }
            if (Rand.Value >= .8f)
            {
                //crushing attack
                pointsNeeded = Mathf.RoundToInt(Rand.Range(1.4f, 1.8f) * pointsNeeded);
            }
            else
            {
                pointsNeeded = Mathf.RoundToInt(Rand.Range(1.1f, 1.5f) * pointsNeeded);
            }
            return Mathf.Clamp(pointsNeeded, 50, 2000000);
        }

        public static int CalculateTraderPoints(RimWarSettlementComp targetTown)
        {
            int pointsNeeded = 0;

            if (targetTown.parent.Faction == Faction.OfPlayerSilentFail)
            {
                pointsNeeded = targetTown.RimWarPoints;
            }
            else
            {
                pointsNeeded = Mathf.RoundToInt(targetTown.RimWarPoints * .25f);
            }

            pointsNeeded = Mathf.RoundToInt(Rand.Range(.75f, 1.25f) * pointsNeeded);

            return Mathf.Clamp(pointsNeeded, 200, 1000000);
        }

        public static int CalculateSettlerPoints(RimWarSettlementComp originTown)
        {
            int pointsNeeded = Mathf.RoundToInt(originTown.RimWarPoints * .5f);
            //pointsNeeded = Mathf.RoundToInt(Rand.Range(.6f, 1.2f) * pointsNeeded);
            return Mathf.Clamp(pointsNeeded, 300, 1000000);
        }

        public static int CalculateDiplomatPoints(RimWarSettlementComp originTown)
        {
            int pointsNeeded = Rand.Range(100, 200);
            return Mathf.Clamp(pointsNeeded, 100, 1000000);
        }

        public static int CalculateScoutMissionPoints(RimWarData rwd, int targetPoints)
        {
            float pointsNeeded = 0;
            pointsNeeded = Rand.Range(.9f, 1.1f) * targetPoints;
            if (rwd.behavior == RimWarBehavior.Expansionist)
            {
                pointsNeeded *= 1.15f;
            }
            else if (rwd.behavior == RimWarBehavior.Aggressive)
            {
                pointsNeeded *= 1.15f;
            }
            return Mathf.Clamp(Mathf.RoundToInt(pointsNeeded), 50, 1000000);
        }

        // Job (worker-safe) variants of the formulas above: same math, random numbers from the job's seeded generator.

        public static int CalculateWarbandPointsForRaid(int targetPoints, bool targetIsPlayer, System.Random rng)
        {
            int pointsNeeded = targetIsPlayer ? Mathf.RoundToInt(targetPoints * 1.25f) : targetPoints;
            if (rng.Value() >= .8f)
            {
                //crushing attack
                pointsNeeded = Mathf.RoundToInt(rng.Range(1.4f, 1.8f) * pointsNeeded);
            }
            else
            {
                pointsNeeded = Mathf.RoundToInt(rng.Range(1.1f, 1.5f) * pointsNeeded);
            }
            return Mathf.Clamp(pointsNeeded, 50, 2000000);
        }

        public static int CalculateTraderPoints(int townPoints, bool townIsPlayer, System.Random rng)
        {
            int pointsNeeded = townIsPlayer ? townPoints : Mathf.RoundToInt(townPoints * .25f);
            pointsNeeded = Mathf.RoundToInt(rng.Range(.75f, 1.25f) * pointsNeeded);
            return Mathf.Clamp(pointsNeeded, 200, 1000000);
        }

        public static int CalculateDiplomatPoints(System.Random rng)
        {
            return Mathf.Clamp(rng.Range(100, 200), 100, 1000000);
        }

        public static int CalculateScoutMissionPoints(RimWarBehavior behavior, int targetPoints, System.Random rng)
        {
            float pointsNeeded = rng.Range(.9f, 1.1f) * targetPoints;
            if (behavior == RimWarBehavior.Expansionist || behavior == RimWarBehavior.Aggressive)
            {
                pointsNeeded *= 1.15f;
            }
            return Mathf.Clamp(Mathf.RoundToInt(pointsNeeded), 50, 1000000);
        }

        public static float GetFactionTechLevelMultiplier(Faction faction)
        {
            if (faction != null)
            {
                if (faction.def.techLevel != TechLevel.Animal && faction.def.techLevel != TechLevel.Undefined)
                {
                    if (faction.def.techLevel == TechLevel.Neolithic)
                    {
                        return .8f;
                    }
                    else if (faction.def.techLevel == TechLevel.Medieval)
                    {
                        return .9f;
                    }
                    else if (faction.def.techLevel == TechLevel.Industrial)
                    {
                        return 1f;
                    }
                    else if (faction.def.techLevel == TechLevel.Spacer)
                    {
                        return 1.1f;
                    }
                    else if (faction.def.techLevel == TechLevel.Ultra)
                    {
                        return 1.2f;
                    }
                    else if (faction.def.techLevel == TechLevel.Archotech)
                    {
                        return 1.25f;
                    }
                    else
                    {
                        return 1f;
                    }
                }
                else
                {
                    return 1f;
                }
            }
            else
            {
                return 0f;
            }
        }

        public static float GetDifficultyMultiplierFromStoryteller()
        {
            Options.SettingsRef settingsRef = new Options.SettingsRef();
            if (settingsRef.storytellerBasedDifficulty)
            {
                return Mathf.Clamp(.5f + (.5f * Find.Storyteller.difficulty.threatScale), .75f, 1.25f);
            }
            return settingsRef.rimwarDifficulty;
        }

        public static RimWarBehavior GetRandomBehavior
        {
            get
            {
                int rnd = Rand.RangeInclusive(0, 5);
                if (rnd == 0)
                {
                    return RimWarBehavior.Expansionist;
                }
                else if (rnd == 1)
                {
                    return RimWarBehavior.Cautious;
                }
                else if (rnd == 2)
                {
                    return RimWarBehavior.Merchant;
                }
                else if (rnd == 3)
                {
                    return RimWarBehavior.Aggressive;
                }
                else if (rnd == 4)
                {
                    return RimWarBehavior.Warmonger;
                }
                else
                {
                    return RimWarBehavior.Random;
                }
            }
        }

        public static void CalculateFactionBehaviorWeights(RimWarData rimwarObject)
        {
            float settlerChance = 0;
            float warbandChance = 1;
            float scoutChance = 0;
            float warbandLaunchChance = 0;
            float diplomatChance = 0;
            float caravanChance = 0;
            float totalChance = 1f;

            Options.SettingsRef settingsRef = new Options.SettingsRef();

            if (rimwarObject.behavior == RimWarBehavior.Random)
            {
                if (rimwarObject.createsSettlements)
                {
                    settlerChance = 1f;
                }
                warbandChance = 3f;
                scoutChance = 4f;
                if (rimwarObject.CanLaunch)
                {
                    warbandLaunchChance = 2f;
                }
                if (settingsRef.createDiplomats)
                {
                    diplomatChance = 1f;
                }
                else
                {
                    diplomatChance = 0f;
                }
                caravanChance = 3f;
            }
            if (rimwarObject.behavior == RimWarBehavior.Aggressive)
            {
                if (rimwarObject.createsSettlements)
                {
                    settlerChance = 2f;
                }
                warbandChance = 4f;
                scoutChance = 4f;
                if (rimwarObject.CanLaunch)
                {
                    warbandLaunchChance = 4f;
                }
                if (!(rimwarObject.behavior == RimWarBehavior.Warmonger))
                {
                    if (settingsRef.createDiplomats)
                    {
                        diplomatChance = 1f;
                    }
                    else
                    {
                        diplomatChance = 0f;
                    }
                }
                caravanChance = 5f;
            }
            if (rimwarObject.behavior == RimWarBehavior.Cautious)
            {
                if (rimwarObject.createsSettlements)
                {
                    settlerChance = 2f;
                }
                warbandChance = 2f;
                scoutChance = 4f;
                if (rimwarObject.CanLaunch)
                {
                    warbandLaunchChance = 3f;
                }
                if (!(rimwarObject.behavior == RimWarBehavior.Warmonger))
                {
                    if (settingsRef.createDiplomats)
                    {
                        diplomatChance = 2f;
                    }
                    else
                    {
                        diplomatChance = 0f;
                    }
                }
                caravanChance = 5f;
            }
            if (rimwarObject.behavior == RimWarBehavior.Expansionist)
            {
                if (rimwarObject.createsSettlements)
                {
                    settlerChance = 3f;
                }
                warbandChance = 3f;
                scoutChance = 3f;
                if (rimwarObject.CanLaunch)
                {
                    warbandLaunchChance = 1f;
                }
                if (!(rimwarObject.behavior == RimWarBehavior.Warmonger))
                {
                    if (settingsRef.createDiplomats)
                    {
                        diplomatChance = 2f;
                    }
                    else
                    {
                        diplomatChance = 0f;
                    }
                }
                caravanChance = 4f;
            }
            if (rimwarObject.behavior == RimWarBehavior.Merchant)
            {
                if (rimwarObject.createsSettlements)
                {
                    settlerChance = 2f;
                }
                warbandChance = 3f;
                scoutChance = 3f;
                if (rimwarObject.CanLaunch)
                {
                    warbandLaunchChance = 1f;
                }
                if (!(rimwarObject.behavior == RimWarBehavior.Warmonger))
                {
                    if (settingsRef.createDiplomats)
                    {
                        diplomatChance = 2f;
                    }
                    else
                    {
                        diplomatChance = 0f;
                    }
                }
                caravanChance = 6f;
            }
            if (rimwarObject.behavior == RimWarBehavior.Warmonger)
            {
                if (rimwarObject.createsSettlements)
                {
                    settlerChance = 3f;
                }
                warbandChance = 7f;
                scoutChance = 4f;
                if (rimwarObject.CanLaunch)
                {
                    warbandLaunchChance = 5f;
                }
                if (!(rimwarObject.behavior == RimWarBehavior.Warmonger))
                {
                    if (settingsRef.createDiplomats)
                    {
                        diplomatChance = 2f;
                    }
                    else
                    {
                        diplomatChance = 0f;
                    }
                }
                caravanChance = 5f;
            }
            totalChance = settlerChance + warbandChance + scoutChance + warbandLaunchChance + diplomatChance + caravanChance;
            rimwarObject.settlerChance = settlerChance / totalChance;
            rimwarObject.warbandChance = (settlerChance + warbandChance) / totalChance;
            rimwarObject.scoutChance = (settlerChance + warbandChance + scoutChance) / totalChance;
            rimwarObject.warbandLaunchChance = (settlerChance + warbandChance + scoutChance + warbandLaunchChance) / totalChance;
            rimwarObject.diplomatChance = (settlerChance + warbandChance + scoutChance + warbandLaunchChance + diplomatChance) / totalChance;
            rimwarObject.caravanChance = (settlerChance + warbandChance + scoutChance + warbandLaunchChance + diplomatChance + caravanChance) / totalChance;
        }

        public static float GetBiomeMultiplier(BiomeDef biome)
        {
            float plantDensity = biome.plantDensity * 2f;
            float animalDensity = biome.animalDensity;
            float movementDifficulty = biome.movementDifficulty;
            if (movementDifficulty < .1f)
            {
                movementDifficulty = .1f;
            }
            float forageability = 2 * biome.forageability;
            float crops = forageability / movementDifficulty;
            float disease = biome.diseaseMtbDays / 100f;

            float mult = (plantDensity + animalDensity + crops) * disease;
            //Temperate Forest = 3.5
            //Boreal Forest = 3.012
            //Temperate Swamp = 2.51
            //Tropical Rainforest = 2.87
            //Tropical Swamp = 2.66
            //Cold Bog = 2.14
            //Arid Shrubland = 2.132
            //Tundra = 1.984
            //Desert = 0.9
            //Ice Sheet = 0.18
            //Extreme Desert  = 0.1

            return Mathf.Clamp(mult, .5f, 5f);
        }

        public static List<RimWarSettlementComp> GetRimWarSettlements(List<RimWarData> rwdList)
        {
            List<RimWarSettlementComp> tmpSettlements = new List<RimWarSettlementComp>();
            tmpSettlements.Clear();
            for (int j = 0; j < rwdList.Count; j++)
            {
                RimWarData rwd = rwdList[j];
                for (int i = 0; i < rwd.WarSettlementComps.Count; i++)
                {
                    tmpSettlements.Add(rwd.WarSettlementComps[i]);
                }
            }
            return tmpSettlements;
        }

        public static void UpdateRWDSettlementLists(RimWarData rwd)
        {
            MainThread.Verify();
            List<RimWorld.Planet.Settlement> tmpSettlements = new List<RimWorld.Planet.Settlement>();
            tmpSettlements.Clear();
            List<RimWorld.Planet.Settlement> settlementList = Find.WorldObjects.Settlements; //GetRimWarSettlements(GetRimWarData());
            rwd.HostileSettlements.Clear();
            rwd.NonHostileSettlements.Clear();
            for (int i = 0; i < settlementList.Count; i++)
            {
                RimWorld.Planet.Settlement wos = settlementList[i];
                RimWarSettlementComp rwsc = wos.GetComponent<RimWarSettlementComp>();
                if (wos.Faction != null && rwsc != null && rwsc.RWD.behavior != RimWarBehavior.Excluded)
                {
                    if (wos.Faction.HostileTo(rwd.RimWarFaction))
                    {
                        rwd.HostileSettlements.Add(wos);
                    }
                    else
                    {
                        rwd.NonHostileSettlements.Add(wos);
                    }
                }
            }
        }

        public static List<RimWorld.Planet.Settlement> GetRimWorldSettlementsInRange(PlanetTile from, int range)
        {
            List<RimWorld.Planet.Settlement> tmpSettlements = new List<RimWorld.Planet.Settlement>();
            tmpSettlements.Clear();
            List<WorldObject> worldObjects = GetWorldObjectsInRange(from, range);
            for (int i = 0; i < worldObjects.Count; i++)
            {
                if (worldObjects[i] is RimWorld.Planet.Settlement rws)
                {
                    tmpSettlements.Add(rws);
                }
            }
            return tmpSettlements;
        }

        public static List<RimWarSettlementComp> GetRimWarSettlementsInRange(PlanetTile from, int range,
                                                                             List<RimWarData> rwdList, RimWarData rwd)
        {
            List<RimWarSettlementComp> tmpSettlements = new List<RimWarSettlementComp>();
            tmpSettlements.Clear();
            if (rwdList != null && rwdList.Count > 0)
            {
                List<RimWarData> rwdInst = rwdList.InRandomOrder().ToList();
                for (int i = 0; i < rwdInst.Count; i++)
                {
                    if (rwdInst[i] == rwd || rwdInst[i].WorldSettlements == null || rwdInst[i].WorldSettlements.Count <= 0)
                    {
                        continue;
                    }
                    List<RimWorld.Planet.Settlement> wosList = rwdList[i].WorldSettlements.InRandomOrder().ToList();
                    for (int j = 0; j < wosList.Count; j++)
                    {
                        RimWorld.Planet.Settlement settlement = wosList[j];
                        PlanetTile to = settlement.Tile;
                        //int ticksToArrive = Utility.ArrivalTimeEstimator.EstimatedTicksToArrive(from, to, 1);
                        //int tileDistance = Find.WorldGrid.TraversalDistanceBetween(from, to, false, range);
                        int tileDistance = (int)Find.WorldGrid.ApproxDistanceInTiles(from, to);
                        if (tileDistance != 0 && tileDistance <= range)
                        {
                            tileDistance = Find.WorldGrid.TraversalDistanceBetween(from, to, false, range);
                            if (tileDistance <= range)
                            {
                                RimWarSettlementComp rwsc = settlement.GetComponent<RimWarSettlementComp>();
                                if (rwsc != null)
                                {
                                    tmpSettlements.Add(rwsc);
                                }
                                if (tmpSettlements.Count >= 3)
                                {
                                    return tmpSettlements;
                                }
                            }
                        }
                    }
                }
            }
            Get_WCPT().settlementSearches++;
            return tmpSettlements;
        }

        public static RimWarSettlementComp GetClosestSettlementOfFaction(Faction faction, PlanetTile tile, int maxRange)
        {
            List<RimWarSettlementComp> settlementsInRange = WorldUtility.GetRimWarDataForFaction(faction).WarSettlementComps;
            RimWarSettlementComp closestSettlement = null;
            float closestDist = 0f;
            if (settlementsInRange != null && settlementsInRange.Count > 0)
            {
                for (int i = 0; i < settlementsInRange.Count; i++)
                {
                    if (!(Find.WorldGrid.ApproxDistanceInTiles(tile, settlementsInRange[i].parent.Tile) <= maxRange))
                    {
                        continue;
                    }
                    if (closestSettlement != null)
                    {
                        //if(Find.WorldGrid.TraversalDistanceBetween(tile, settlementsInRange[i].Tile, false, maxRange) < Find.WorldGrid.TraversalDistanceBetween(tile, closestSettlement.Tile, false, maxRange))
                        //{
                        //    closestSettlement = settlementsInRange[i];
                        //}

                        float otherDist = Find.WorldGrid.ApproxDistanceInTiles(tile, settlementsInRange[i].parent.Tile);
                        if (otherDist < closestDist)
                        {
                            closestDist = otherDist;
                            closestSettlement = settlementsInRange[i];
                        }
                    }
                    else
                    {
                        closestSettlement = settlementsInRange[i];
                        closestDist = Find.WorldGrid.ApproxDistanceInTiles(tile, closestSettlement.parent.Tile);
                    }
                }
            }
            return closestSettlement;
        }

        public static RimWorld.Planet.Settlement GetClosestSettlementInRWDTo(RimWarData rwd, PlanetTile tile,
                                                                             int maxEvalRange = 100)
        {
            MainThread.Verify();
            if (rwd != null && rwd.WorldSettlements != null && rwd.WorldSettlements.Count > 0)
            {
                // TraversalDistanceBetween is a world flood fill (a 4s edge case was measured when it ran for every
                // settlement), so rank by the cheap approximate distance and only path-check the nearest few.
                List<RimWorld.Planet.Settlement> settlements = rwd.WorldSettlements
                    .Where(s => s != null && !s.Destroyed)
                    .OrderBy(s => Find.WorldGrid.ApproxDistanceInTiles(tile, s.Tile))
                    .Take(ClosestSettlementPathChecks)
                    .ToList();
                RimWorld.Planet.Settlement closestSettlement = null;
                int distance = 0;
                for (int i = 0; i < settlements.Count; i++)
                {
                    if (closestSettlement == null)
                    {
                        closestSettlement = settlements[i];
                        distance = Find.WorldGrid.TraversalDistanceBetween(tile, closestSettlement.Tile, false, 500);
                    }
                    else
                    {
                        int dist = Find.WorldGrid.TraversalDistanceBetween(tile, settlements[i].Tile, false, maxEvalRange);
                        if (dist < distance)
                        {
                            closestSettlement = settlements[i];
                            distance = dist;
                        }
                    }
                    if (distance < 25)
                    {
                        break;
                    }
                }
                return closestSettlement;
            }
            return null;
        }

        public static List<RimWorld.Planet.Settlement> GetHostileSettlementsInRange(
            PlanetTile from, int range, Faction faction)
        {
            List<RimWorld.Planet.Settlement> settlementsInRange = GetRimWorldSettlementsInRange(from, range);
            List<RimWorld.Planet.Settlement> tmpSettlements = new List<RimWorld.Planet.Settlement>();
            tmpSettlements.Clear();
            for (int i = 0; i < settlementsInRange.Count; i++)
            {
                if (settlementsInRange[i].Faction.HostileTo(faction))
                {
                    tmpSettlements.Add(settlementsInRange[i]);
                }
            }
            return tmpSettlements;
        }

        public static List<RimWorld.Planet.Settlement> GetNonHostileRimWarSettlementsInRange(
            PlanetTile from, int range, Faction faction, List<RimWarData> rwdList, RimWarData rwd)
        {
            List<RimWorld.Planet.Settlement> settlementsInRange = GetRimWorldSettlementsInRange(from, range);
            List<RimWorld.Planet.Settlement> tmpSettlements = settlementsInRange.Except(GetHostileSettlementsInRange(from, range, faction)).ToList();
            return tmpSettlements;
        }

        public static List<RimWorld.Planet.Settlement> GetFriendlySettlementsInRange(
            PlanetTile from, int range, Faction thisFaction, List<RimWarData> rwdList, RimWarData rwd)
        {
            List<RimWorld.Planet.Settlement> settlementsInRange = GetRimWorldSettlementsInRange(from, range);
            List<RimWorld.Planet.Settlement> tmpSettlements = new List<RimWorld.Planet.Settlement>();
            tmpSettlements.Clear();
            if (settlementsInRange != null && settlementsInRange.Count > 0)
            {
                for (int i = 0; i < settlementsInRange.Count; i++)
                {
                    if (settlementsInRange[i].Faction == thisFaction)
                    {
                        tmpSettlements.Add(settlementsInRange[i]);
                    }
                }
            }
            return tmpSettlements;
        }

        public static RimWarSettlementComp GetRimWarSettlementAtTile(PlanetTile tile)
        {
            RimWarSettlementComp rwsc = null;
            RimWorld.Planet.Settlement wos = Find.WorldObjects.SettlementAt(tile);
            if (wos != null)
            {
                rwsc = wos.GetComponent<RimWarSettlementComp>();
            }
            return rwsc;
            ////List<RimWarData> rwd = GetRimWarData();
            ////if(rwd != null && rwd.Count > 0)
            ////{
            ////    for(int i =0; i < rwd.Count; i++)
            ////    {
            ////        if(rwd[i].FactionSettlements != null && rwd[i].FactionSettlements.Count > 0)
            ////        {
            ////            List<Settlement> rwdSettlements = rwd[i].FactionSettlements;
            ////            for(int j =0; j< rwdSettlements.Count; j++)
            ////            {
            ////                Settlement settlement = rwdSettlements[j];
            ////                if(settlement.Tile == tile)
            ////                {
            ////                    return settlement;
            ////                }
            ////            }
            ////        }
            ////    }
            ////}
        }

        public static List<RimWorld.Planet.Settlement> GetHostileSettlementsToRWD(RimWarData rwd)
        {
            List<RimWorld.Planet.Settlement> tmpList = new List<RimWorld.Planet.Settlement>();
            List<RimWorld.Planet.Settlement> allSettlements = Find.WorldObjects.Settlements;
            //List<Settlement> tmpList = new List<Settlement>();
            tmpList.Clear();
            for (int i = 0; i < allSettlements.Count; i++)
            {
                if (allSettlements[i].Faction.HostileTo(rwd.RimWarFaction))
                {
                    tmpList.Add(allSettlements[i]);
                }
            }
            return tmpList;
        }

        public static List<WarObject> GetRimWarObjectsAt(PlanetTile tile)
        {
            List<WarObject> warObjects = new List<WarObject>();
            List<WorldObject> worldObjects = LiveWorldObjects;
            if (worldObjects != null && worldObjects.Count > 0)
            {
                for (int i = 0; i < worldObjects.Count; i++)
                {
                    WorldObject wo = worldObjects[i];
                    if (wo.Tile == tile && wo is WarObject)
                    {
                        warObjects.Add(wo as WarObject);
                    }
                }
            }
            return warObjects;
        }

        public static List<WorldObject> GetWorldObjectsInRange(PlanetTile from, float range)
        {
            if (from.Layer == Find.WorldGrid.Orbit)
            {
                Log.WarningOnce("Attempting to GetWorldObjectsInRange while in space", 664799);
                return null;
            }

            // Filter by range first, then shuffle only the matches: same random subset of at most
            // maxObjectsPerScan objects as shuffling the whole world, without copying every object each call.
            List<WorldObject> worldObjects = LiveWorldObjects;
            List<WorldObject> objectsInRange = new List<WorldObject>();
            for (int i = 0; i < worldObjects.Count; i++)
            {
                PlanetTile to = worldObjects[i].Tile;

                // Probably in future add attacks between same layers
                if (to.Layer == Find.WorldGrid.Orbit)
                {
                    continue;
                }

                if (from == to || Find.WorldGrid.ApproxDistanceInTiles(from, to) <= range)
                {
                    objectsInRange.Add(worldObjects[i]);
                }
            }
            objectsInRange.Shuffle();
            if (objectsInRange.Count > maxObjectsPerScan)
            {
                objectsInRange.RemoveRange(maxObjectsPerScan, objectsInRange.Count - maxObjectsPerScan);
            }
            return objectsInRange;
        }

        public static List<WorldObject> GetAllWorldObjectsAt(PlanetTile tile)
        {
            List<WorldObject> tmpObjects = new List<WorldObject>();
            List<WorldObject> worldObjects = LiveWorldObjects;
            if (worldObjects != null)
            {
                for (int i = 0; i < worldObjects.Count; i++)
                {
                    if (tile == worldObjects[i].Tile)
                    {
                        tmpObjects.Add(worldObjects[i]);
                        continue;
                    }
                }
            }
            return tmpObjects;
        }

        public static List<WorldObject> GetAllWorldObjectsAtExcept(PlanetTile tile, WorldObject woThis)
        {
            List<WorldObject> tmpObjects = new List<WorldObject>();
            List<WorldObject> worldObjects = LiveWorldObjects;
            if (worldObjects != null)
            {
                for (int i = 0; i < worldObjects.Count; i++)
                {
                    if (tile == worldObjects[i].Tile && woThis != worldObjects[i])
                    {
                        tmpObjects.Add(worldObjects[i]);
                        continue;
                    }
                }
            }
            return tmpObjects;
        }

        public static List<Warband> GetHostileWarbandsInRange(PlanetTile from, int range, Faction faction)
        {
            List<Warband> tmpWarbands = new List<Warband>();
            tmpWarbands.Clear();
            List<WorldObject> tmpObjects = GetWorldObjectsInRange(from, range);
            if (tmpObjects != null && tmpObjects.Count > 0)
            {
                for (int i = 0; i < tmpObjects.Count; i++)
                {
                    if (tmpObjects[i] is Warband && tmpObjects[i].Faction.HostileTo(faction))
                    {
                        tmpWarbands.Add(tmpObjects[i] as Warband);
                    }
                }
            }
            return tmpWarbands;
        }

        public static List<WarObject> GetHostileWarObjectsInRange(PlanetTile from, int range, Faction faction)
        {
            List<WarObject> tmpWarObjects = new List<WarObject>();
            tmpWarObjects.Clear();
            List<WorldObject> tmpObjects = GetWorldObjectsInRange(from, range);
            if (tmpObjects != null && tmpObjects.Count > 0)
            {
                for (int i = 0; i < tmpObjects.Count; i++)
                {
                    if (tmpObjects[i] is WarObject && tmpObjects[i].Faction.HostileTo(faction))
                    {
                        tmpWarObjects.Add(tmpObjects[i] as WarObject);
                    }
                }
            }
            return tmpWarObjects;
        }

        public static List<WarObject> GetWarObjectsInFaction(Faction faction)
        {
            List<WarObject> tmpWarObjects = new List<WarObject>();
            List<WorldObject> tmpObjects = LiveWorldObjects;
            if (tmpObjects != null && tmpObjects.Count > 0)
            {
                for (int i = 0; i < tmpObjects.Count; i++)
                {
                    if (tmpObjects[i] is WarObject && tmpObjects[i].Faction == faction)
                    {
                        tmpWarObjects.Add(tmpObjects[i] as WarObject);
                    }
                }
            }
            return tmpWarObjects;
        }

        public static List<WorldObject> GetWorldObjectsInFaction(Faction faction)
        {
            List<WorldObject> tmpWorldObjects = new List<WorldObject>();
            List<WorldObject> tmpObjects = LiveWorldObjects;
            if (tmpObjects != null && tmpObjects.Count > 0)
            {
                for (int i = 0; i < tmpObjects.Count; i++)
                {
                    if (tmpObjects[i] is WorldObject && tmpObjects[i].Faction == faction && IsValidRWWO(tmpObjects[i]))
                    {
                        tmpWorldObjects.Add(tmpObjects[i] as WorldObject);
                    }
                }
            }
            return tmpWorldObjects;
        }

        public static bool IsValidRWWO(WorldObject wo)
        {
            RimWarSettlementComp rwsc = wo.GetComponent<RimWarSettlementComp>();
            if (rwsc != null)
            {
                return true;
            }
            return false;
        }

        private static int factionCount = 0;
        public static void ValidateFactions(bool forced = false)
        {
            if (true)
            {
                List<Faction> factions = Find.FactionManager.AllFactionsVisible.ToList();
                if (factionCount != factions.Count || forced)
                {
                    //Log.Message("validating factions");
                    factionCount = factions.Count;
                    for (int i = 0; i < factions.Count; i++)
                    {
                        List<FactionRelation> fr = Traverse.Create(root: factions[i]).Field(name: "relations").GetValue<List<FactionRelation>>();
                        if (fr == null || fr.Count <= 0)
                        {
                            fr = new List<FactionRelation>();
                            fr.Clear();
                            for (int j = 0; j < factions.Count; j++)
                            {
                                CreateFactionRelation(factions[i], factions[j]);
                            }
                        }
                        WorldUtility.Get_WCPT().AddRimWarFaction(factions[i]);
                    }

                    List<RimWarData> rwdList = WorldUtility.GetRimWarData();
                    bool hasRelation = false;
                    for (int k = 0; k < rwdList.Count; k++)
                    {
                        _ = rwdList[k].GetCapitol;
                        for (int i = 0; i < factions.Count; i++)
                        {
                            List<FactionRelation> fr = Traverse.Create(root: factions[i]).Field(name: "relations").GetValue<List<FactionRelation>>();
                            for (int j = 0; j < fr.Count; j++)
                            {
                                if (fr[j].other == rwdList[k].RimWarFaction)
                                {
                                    hasRelation = true;
                                    break;
                                }
                            }
                            if (!hasRelation)
                            {
                                CreateFactionRelation(factions[i], rwdList[k].RimWarFaction);
                            }
                        }
                    }
                }
            }
        }

        public static void ValidateObjectFactions(bool forced = false)
        {
            List<WorldObject> woList = LiveWorldObjects;
            if (woList != null && woList.Count > 0)
            {
                for (int i = 0; i < woList.Count; i++)
                {
                    WarObject rwo = woList[i] as WarObject;
                    if (rwo == null)
                    {
                        continue;
                    }

                    if (rwo.rimwarData == null || rwo.rimwarData.RimWarFaction == null)
                    {
                        continue;
                    }

                    List<RimWarData> rwdList = WorldUtility.Get_WCPT().RimWarData;
                    for (int j = 0; j < rwdList.Count; j++)
                    {
                        RimWarData rwd = rwdList[j];
                        if (rwd != null && rwd.RimWarFaction != null &&
                            rwd.RimWarFaction != rwo.Faction &&
                            rwd.RimWarFaction.Name == rwo.Faction.Name)
                        {
                            rwo.SetFaction(rwd.RimWarFaction);
                        }
                    }
                }
            }
        }

        public static FactionRelation CreateFactionRelation(Faction thisFaction, Faction otherFaction)
        {
            if (thisFaction == null || otherFaction == null || thisFaction == otherFaction)
            {
                return null;
            }

            //Log.Message("creating relation between " + thisFaction.Name + " and " + otherFaction.Name);
            List<FactionRelation> fr = Traverse.Create(root: thisFaction).Field(name: "relations").GetValue<List<FactionRelation>>();
            if (fr == null)
            {
                fr = new List<FactionRelation>();
                Traverse.Create(root: thisFaction).Field(name: "relations").SetValue(fr);
            }

            // Never create a duplicate; this also makes nested calls for the same pair harmless
            for (int i = 0; i < fr.Count; i++)
            {
                if (fr[i].other == otherFaction)
                {
                    return fr[i];
                }
            }

            FactionRelation _fr = new FactionRelation();
            _fr.other = otherFaction;
            _fr.baseGoodwill = Rand.Range(-100, 100);
            _fr.kind = FactionRelationKind.Neutral;

            // Add BEFORE the threshold check so a re-entrant RelationWith finds it instead of creating it again.
            fr.Add(_fr);

            _fr.CheckKindThresholds(thisFaction, false, "", GlobalTargetInfo.Invalid, out _);
            return _fr;
        }

        public static bool IsValidSettlement(WorldObject wo)
        {
            if (wo == null)
            {
                return false;
            }
            if (!(wo is RimWorld.Planet.Settlement))
            {
                return false;
            }
            RimWorld.Planet.Settlement wos = wo as RimWorld.Planet.Settlement;
            if (!wos.Destroyed && wos.Faction != null)
            {
                if (wo.def.defName == "Settlement" || wo.def.defName == "City_Faction" || wo.def.defName == "City_Citadel" || wo.def.defName == "FactionBaseGenerator")
                {
                    return true;
                }
            }
            return false;
        }

        public static bool PlayerSettlementAcceptsTradersFrom(RimWorld.Planet.Settlement settlement, Faction faction)
        {
            MainThread.Verify();
            if (settlement == null || faction == null || settlement.Faction != Faction.OfPlayer || !settlement.HasMap)
            {
                return true;
            }
            List<TraderKindDef> traderKinds = faction.def.caravanTraderKinds;
            if (traderKinds.NullOrEmpty())
            {
                return true;
            }
            return TraderKindProbe.AnyTraderKindAllowed(traderKinds, settlement.Map, faction);
        }

        private sealed class TraderKindProbe : IncidentWorker_TraderCaravanArrival
        {
            private static readonly TraderKindProbe instance = new TraderKindProbe { def = IncidentDefOf.TraderCaravanArrival };

            public static bool AnyTraderKindAllowed(List<TraderKindDef> traderKinds, Map map, Faction faction)
            {
                for (int i = 0; i < traderKinds.Count; i++)
                {
                    if (instance.TraderKindCommonality(traderKinds[i], map, faction) > 0f)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool FactionCanTrade(Faction faction)
        {
            for (int i = 0; i < Find.FactionManager.AllFactionsListForReading.Count; i++)
            {
                Faction x = Find.FactionManager.AllFactionsListForReading[i];
                if (x == faction && !x.IsPlayer && !x.Hidden && !x.temporary && x.def.humanlikeFaction && x.def.caravanTraderKinds.Any()) //  )
                {
                    return !x.def.pawnGroupMakers.NullOrEmpty();
                }
            }
            return false;
        }

        public static bool FactionCanFight(int points, Faction faction)
        {
            for (int i = 0; i < Find.FactionManager.AllFactionsListForReading.Count; i++)
            {
                Faction f = Find.FactionManager.AllFactionsListForReading[i];
                if (f == faction && !f.Hidden && !f.temporary && !f.defeated && f.def.pawnGroupMakers != null && f.def.pawnGroupMakers.Any((PawnGroupMaker x) => x.kindDef == PawnGroupKindDefOf.Combat))
                {
                    return points >= f.def.MinPointsToGeneratePawnGroup(PawnGroupKindDefOf.Combat);
                }
            }
            return false;
        }

        public static WorldObject ReturnCloserWorldObjectTo(WorldObject wo1, WorldObject wo2, PlanetTile to)
        {
            float d1 = Find.WorldGrid.ApproxDistanceInTiles(wo1.Tile, to);
            float d2 = Find.WorldGrid.ApproxDistanceInTiles(wo2.Tile, to);
            return d1 <= d2 ? wo1 : wo2;
        }

        public static bool IsVassalFaction(Faction f)
        {
            if (f.def.defName == "PColony")
            {
                return true;
            }
            return false;
        }

        public static bool AnyThreatsOnMap(Map map, Faction faction, out TaggedString threats)
        {
            var fallout = map.GameConditionManager.ConditionIsActive(GameConditionDefOf.ToxicFallout);
            var potentiallyDangerous = map.mapPawns.AllPawnsSpawned.Where(p => !p.Dead && !p.IsPrisoner && !p.Downed && !p.Position.Fogged(map) && !p.InContainerEnclosed).ToArray();
            var hostileFactions = potentiallyDangerous.Where(p => p.Faction != null).Select(p => p.Faction).Where(f => f.HostileTo(Faction.OfPlayer) || f.HostileTo(faction)).ToArray();
            var winter = map.GameConditionManager.ConditionIsActive(GameConditionDefOf.VolcanicWinter);
            var temp = faction.def.allowedArrivalTemperatureRange.Includes(map.mapTemperature.OutdoorTemp) && faction.def.allowedArrivalTemperatureRange.Includes(map.mapTemperature.SeasonalTemp);
            var manhunters = potentiallyDangerous.Where(p => p.InAggroMentalState);

            threats = null;

            if (temp && !fallout && !winter && !hostileFactions.Any() && !manhunters.Any())
            {
                return false;
            }

            var reasonList = new List<string>();
            if (fallout) reasonList.Add("- " + GameConditionDefOf.ToxicFallout.LabelCap);
            if (winter) reasonList.Add("- " + GameConditionDefOf.VolcanicWinter.LabelCap);
            if (!temp) reasonList.Add("- " + "Temperature".Translate());

            foreach (var f in hostileFactions)
            {
                reasonList.Add("- " + f.def.pawnsPlural.CapitalizeFirst());
            }

            var manhunterNames = manhunters.GroupBy(p => p.MentalStateDef);
            foreach (var manhunter in manhunterNames)
            {
                if (manhunter.Count() > 1)
                    reasonList.Add($"- {manhunter.First().GetKindLabelPlural()} ({manhunter.First().MentalStateDef.label})");
                else if (manhunter.Count() == 1)
                    reasonList.Add($"- {manhunter.First().LabelShort} ({manhunter.First().MentalStateDef.label})");
            }

            threats = reasonList.Distinct().Aggregate((a, b) => a + "\n" + b);
            return true;
        }
    }
}
