using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonSystem
{
    [Serializable]
    public struct DirectionalDoorTile
    {
        public DoorDirection direction;
        public TileBase doorTile;
        public TileBase sideTilePositive;
        public TileBase sideTileNegative;
        [Min(0)] public int sideCount;
    }

    public class GeneratedRoomNode
    {
        public Vector2Int dungeonCoord;
        public RoomPresetSO preset;
        public int distanceFromStart;
        public Dictionary<DoorDirection, GeneratedRoomNode> connections = new Dictionary<DoorDirection, GeneratedRoomNode>();
    }

    public class DungeonGenerator : MonoBehaviour
    {
        [Header("타일맵 참조")]
        public Tilemap floorTilemap;
        public Tilemap decoTilemap;
        public Tilemap doorTilemap;

        [Header("방 프리셋 풀")]
        public List<RoomPresetSO> startRoomPresets = new List<RoomPresetSO>();
        public List<RoomPresetSO> normalRoomPresets = new List<RoomPresetSO>();
        public List<RoomPresetSO> bossRoomPresets = new List<RoomPresetSO>();
        public List<RoomPresetSO> treasureRoomPresets = new List<RoomPresetSO>();
        public List<RoomPresetSO> shopRoomPresets = new List<RoomPresetSO>();

        [Header("방향별 문 및 양옆 타일 설정")]
        public List<DirectionalDoorTile> directionalDoorTiles = new List<DirectionalDoorTile>();

        [Header("통로(Corridor) 설정")]
        public TileBase corridorFloorTile;
        [Min(0)] public int corridorHalfWidth = 1;
        [Min(1)] public int corridorStraightLead = 2;

        [Header("던전 생성 규칙")]
        [Min(3)] public int targetRoomCount = 10;
        public Vector2Int roomCellStride = new Vector2Int(20, 20);
        public int seed = 0;
        public bool randomizeSeedOnGenerate = true;
        public bool clearPreviousOnGenerate = true;

        [Header("런타임 스폰 프리팹 (선택)")]
        public GameObject meleeMonsterPrefab;
        public GameObject chestPrefab;
        public Transform runtimeSpawnRoot;

        private readonly Dictionary<Vector2Int, GeneratedRoomNode> _nodes = new Dictionary<Vector2Int, GeneratedRoomNode>();
        private readonly Dictionary<DoorDirection, DirectionalDoorTile> _doorTileLookup = new Dictionary<DoorDirection, DirectionalDoorTile>();
        private System.Random _rng;

        private void Awake()
        {
            BuildDoorTileLookup();
        }

        private void Start()
        {
            GenerateDungeon();
        }

        private void BuildDoorTileLookup()
        {
            _doorTileLookup.Clear();
            foreach (var entry in directionalDoorTiles)
            {
                if (entry.direction != DoorDirection.None)
                {
                    _doorTileLookup[entry.direction] = entry;
                }
            }
        }

        [ContextMenu("Generate Dungeon Now")]
        public void GenerateDungeon()
        {
            BuildDoorTileLookup();

            if (clearPreviousOnGenerate)
            {
                ClearDungeon();
            }

            if (randomizeSeedOnGenerate || seed == 0)
            {
                seed = Environment.TickCount;
            }
            _rng = new System.Random(seed);

            RoomPresetSO startPreset = PickRandomPreset(startRoomPresets, normalRoomPresets);
            if (startPreset == null)
            {
                Debug.LogError("[DungeonGenerator] 시작방(Start) 또는 일반방(Normal) 프리셋이 비어있습니다.");
                return;
            }

            GeneratedRoomNode startNode = new GeneratedRoomNode
            {
                dungeonCoord = Vector2Int.zero,
                preset = startPreset,
                distanceFromStart = 0
            };
            _nodes[Vector2Int.zero] = startNode;

            ExpandNormalRooms();
            AssignSpecialRooms();
            BuildWorldFromGraph();

            Debug.Log($"<color=#4CFF4C>[DungeonGenerator]</color> Seed: {seed} | 총 생성 방 수: {_nodes.Count}개");
        }

        public void ClearDungeon()
        {
            _nodes.Clear();
            if (floorTilemap != null) floorTilemap.ClearAllTiles();
            if (decoTilemap != null) decoTilemap.ClearAllTiles();
            if (doorTilemap != null && doorTilemap != floorTilemap) doorTilemap.ClearAllTiles();

            if (runtimeSpawnRoot != null)
            {
                for (int i = runtimeSpawnRoot.childCount - 1; i >= 0; i--)
                {
                    DestroyImmediate(runtimeSpawnRoot.GetChild(i).gameObject);
                }
            }
        }

        private void ExpandNormalRooms()
        {
            int safetyCounter = 0;
            int maxSafetyLoops = targetRoomCount * 50;

            while (_nodes.Count < targetRoomCount && safetyCounter < maxSafetyLoops)
            {
                safetyCounter++;

                List<GeneratedRoomNode> existingList = new List<GeneratedRoomNode>(_nodes.Values);
                GeneratedRoomNode sourceNode = existingList[_rng.Next(existingList.Count)];

                DoorDirection[] dirs = { DoorDirection.Up, DoorDirection.Down, DoorDirection.Left, DoorDirection.Right };
                DoorDirection dir = dirs[_rng.Next(dirs.Length)];

                if (sourceNode.connections.ContainsKey(dir)) continue;
                if (!sourceNode.preset.HasDoor(dir)) continue;

                Vector2Int targetCoord = sourceNode.dungeonCoord + ToGridOffset(dir);
                DoorDirection oppositeDir = GetOpposite(dir);

                if (_nodes.TryGetValue(targetCoord, out GeneratedRoomNode existingTarget))
                {
                    if (existingTarget.preset.HasDoor(oppositeDir) && _rng.NextDouble() < 0.35)
                    {
                        sourceNode.connections[dir] = existingTarget;
                        existingTarget.connections[oppositeDir] = sourceNode;
                    }
                    continue;
                }

                RoomPresetSO candidate = PickCompatiblePreset(normalRoomPresets, targetCoord, oppositeDir);
                if (candidate == null) continue;

                GeneratedRoomNode newNode = new GeneratedRoomNode
                {
                    dungeonCoord = targetCoord,
                    preset = candidate,
                    distanceFromStart = sourceNode.distanceFromStart + 1
                };

                _nodes[targetCoord] = newNode;
                sourceNode.connections[dir] = newNode;
                newNode.connections[oppositeDir] = sourceNode;
            }
        }

        private void AssignSpecialRooms()
        {
            List<GeneratedRoomNode> candidates = new List<GeneratedRoomNode>();
            foreach (var node in _nodes.Values)
            {
                if (node.dungeonCoord != Vector2Int.zero)
                {
                    candidates.Add(node);
                }
            }

            if (candidates.Count == 0) return;

            candidates.Sort((a, b) => b.distanceFromStart.CompareTo(a.distanceFromStart));

            GeneratedRoomNode bossCandidate = candidates.Find(n => n.connections.Count == 1) ?? candidates[0];
            RoomPresetSO bossPreset = PickMatchingShapePreset(bossRoomPresets, bossCandidate);
            if (bossPreset != null)
            {
                bossCandidate.preset = bossPreset;
                candidates.Remove(bossCandidate);
            }

            if (candidates.Count > 0)
            {
                GeneratedRoomNode treasureCandidate = candidates.Find(n => n.connections.Count == 1) ?? candidates[_rng.Next(candidates.Count)];
                RoomPresetSO treasurePreset = PickMatchingShapePreset(treasureRoomPresets, treasureCandidate);
                if (treasurePreset != null)
                {
                    treasureCandidate.preset = treasurePreset;
                    candidates.Remove(treasureCandidate);
                }
            }

            if (candidates.Count > 0)
            {
                GeneratedRoomNode shopCandidate = candidates[_rng.Next(candidates.Count)];
                RoomPresetSO shopPreset = PickMatchingShapePreset(shopRoomPresets, shopCandidate);
                if (shopPreset != null)
                {
                    shopCandidate.preset = shopPreset;
                    candidates.Remove(shopCandidate);
                }
            }
        }

        private RoomPresetSO PickCompatiblePreset(List<RoomPresetSO> pool, Vector2Int coord, DoorDirection requiredEntryDir)
        {
            if (pool == null || pool.Count == 0) return null;

            List<RoomPresetSO> valid = new List<RoomPresetSO>();
            foreach (var preset in pool)
            {
                if (preset == null || !preset.HasDoor(requiredEntryDir)) continue;
                if (!FitsNeighbors(preset, coord)) continue;
                valid.Add(preset);
            }

            if (valid.Count == 0) return null;
            return valid[_rng.Next(valid.Count)];
        }

        private RoomPresetSO PickMatchingShapePreset(List<RoomPresetSO> pool, GeneratedRoomNode targetNode)
        {
            if (pool == null || pool.Count == 0) return null;

            DoorDirection requiredMask = DoorDirection.None;
            foreach (var kvp in targetNode.connections)
            {
                requiredMask |= kvp.Key;
            }

            List<RoomPresetSO> exactMatches = new List<RoomPresetSO>();
            foreach (var preset in pool)
            {
                if (preset != null && (preset.availableDoors & requiredMask) == requiredMask)
                {
                    exactMatches.Add(preset);
                }
            }

            if (exactMatches.Count > 0)
            {
                return exactMatches[_rng.Next(exactMatches.Count)];
            }

            return null;
        }

        private bool FitsNeighbors(RoomPresetSO candidate, Vector2Int coord)
        {
            DoorDirection[] dirs = { DoorDirection.Up, DoorDirection.Down, DoorDirection.Left, DoorDirection.Right };
            foreach (var dir in dirs)
            {
                Vector2Int neighborCoord = coord + ToGridOffset(dir);
                if (_nodes.TryGetValue(neighborCoord, out GeneratedRoomNode neighbor))
                {
                    DoorDirection opposite = GetOpposite(dir);
                    bool candidateHasDir = candidate.HasDoor(dir);
                    bool neighborHasOpposite = neighbor.preset.HasDoor(opposite);

                    if (candidateHasDir != neighborHasOpposite)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private void BuildWorldFromGraph()
        {
            Transform parent = runtimeSpawnRoot != null ? runtimeSpawnRoot : transform;

            HashSet<Vector3Int> protectedCells = new HashSet<Vector3Int>();
            HashSet<(Vector2Int, Vector2Int)> carvedCorridorPairs = new HashSet<(Vector2Int, Vector2Int)>();

            foreach (var node in _nodes.Values)
            {
                Vector3Int tileOffset = new Vector3Int(
                    node.dungeonCoord.x * roomCellStride.x,
                    node.dungeonCoord.y * roomCellStride.y,
                    0
                );

                PlaceTiles(floorTilemap, node.preset.floorTiles, tileOffset);
                PlaceTiles(decoTilemap, node.preset.decoTiles, tileOffset);

                foreach (var t in node.preset.floorTiles)
                    protectedCells.Add(t.position + tileOffset);
                foreach (var t in node.preset.decoTiles)
                    protectedCells.Add(t.position + tileOffset);
                foreach (var d in node.preset.doors)
                    protectedCells.Add(d.gridPosition + tileOffset);

                foreach (var conn in node.connections)
                {
                    DoorDirection dir = conn.Key;
                    GeneratedRoomNode neighborNode = conn.Value;

                    if (node.preset.TryGetDoor(dir, out DoorData doorData))
                    {
                        PlaceDoorAndSideTiles(dir, doorData.gridPosition + tileOffset, protectedCells);
                    }

                    var pairKey = MakeUndirectedPairKey(node.dungeonCoord, neighborNode.dungeonCoord);
                    if (carvedCorridorPairs.Add(pairKey))
                    {
                        CarveCorridor(node, dir, neighborNode, protectedCells);
                    }
                }

                if (node.dungeonCoord != Vector2Int.zero)
                {
                    Vector3 roomOriginWorld = floorTilemap != null
                        ? floorTilemap.CellToWorld(tileOffset)
                        : (Vector3)tileOffset;

                    foreach (var sp in node.preset.spawnPoints)
                    {
                        Vector3 worldPos = roomOriginWorld + (Vector3)sp.localPosition;
                        if (sp.type == SpawnPointType.MonsterMelee && meleeMonsterPrefab != null)
                        {
                            Instantiate(meleeMonsterPrefab, worldPos, Quaternion.identity, parent);
                        }
                        else if (sp.type == SpawnPointType.Chest && chestPrefab != null)
                        {
                            Instantiate(chestPrefab, worldPos, Quaternion.identity, parent);
                        }
                    }
                }
            }
        }

        private void PlaceDoorAndSideTiles(DoorDirection dir, Vector3Int doorPos, HashSet<Vector3Int> protectedCells)
        {
            if (!_doorTileLookup.TryGetValue(dir, out DirectionalDoorTile entry)) return;

            Tilemap targetDoorMap = doorTilemap != null ? doorTilemap : floorTilemap;
            if (entry.doorTile != null && targetDoorMap != null)
            {
                targetDoorMap.SetTile(doorPos, entry.doorTile);
                protectedCells.Add(doorPos);
            }

            if (entry.sideCount > 0 && doorTilemap != null)
            {
                Vector3Int sideAxis = (dir == DoorDirection.Up || dir == DoorDirection.Down)
                    ? Vector3Int.right
                    : Vector3Int.up;

                for (int i = 1; i <= entry.sideCount; i++)
                {
                    if (entry.sideTilePositive != null)
                    {
                        Vector3Int posA = doorPos + sideAxis * i;
                        doorTilemap.SetTile(posA, entry.sideTilePositive);
                        protectedCells.Add(posA);
                    }

                    if (entry.sideTileNegative != null)
                    {
                        Vector3Int posB = doorPos - sideAxis * i;
                        doorTilemap.SetTile(posB, entry.sideTileNegative);
                        protectedCells.Add(posB);
                    }
                }
            }
        }

        private void CarveCorridor(GeneratedRoomNode fromNode, DoorDirection dir, GeneratedRoomNode toNode, HashSet<Vector3Int> protectedCells)
        {
            if (floorTilemap == null || corridorFloorTile == null) return;
            if (!fromNode.preset.TryGetDoor(dir, out DoorData startDoor)) return;

            DoorDirection oppositeDir = GetOpposite(dir);
            if (!toNode.preset.TryGetDoor(oppositeDir, out DoorData endDoor)) return;

            Vector3Int fromRoomOffset = new Vector3Int(
                fromNode.dungeonCoord.x * roomCellStride.x,
                fromNode.dungeonCoord.y * roomCellStride.y,
                0
            );
            Vector3Int toRoomOffset = new Vector3Int(
                toNode.dungeonCoord.x * roomCellStride.x,
                toNode.dungeonCoord.y * roomCellStride.y,
                0
            );

            Vector3Int stepDir = new Vector3Int(ToGridOffset(dir).x, ToGridOffset(dir).y, 0);
            Vector3Int startPos = fromRoomOffset + startDoor.gridPosition + stepDir;
            Vector3Int endPos = toRoomOffset + endDoor.gridPosition - stepDir;

            Vector3Int leadPoint = startPos + stepDir * corridorStraightLead;
            Vector3Int endLeadPoint = endPos - stepDir * corridorStraightLead;

            if (dir == DoorDirection.Up || dir == DoorDirection.Down)
            {
                int midY = Mathf.RoundToInt((leadPoint.y + endLeadPoint.y) * 0.5f);
                Vector3Int midPoint = new Vector3Int(leadPoint.x, midY, 0);
                Vector3Int bendCorner = new Vector3Int(endLeadPoint.x, midY, 0);

                PaintLine(startPos, midPoint, protectedCells);
                PaintLine(midPoint, bendCorner, protectedCells);
                PaintLine(bendCorner, endLeadPoint, protectedCells);
                PaintLine(endLeadPoint, endPos, protectedCells);
            }
            else
            {
                int midX = Mathf.RoundToInt((leadPoint.x + endLeadPoint.x) * 0.5f);
                Vector3Int midPoint = new Vector3Int(midX, leadPoint.y, 0);
                Vector3Int bendCorner = new Vector3Int(midX, endLeadPoint.y, 0);

                PaintLine(startPos, midPoint, protectedCells);
                PaintLine(midPoint, bendCorner, protectedCells);
                PaintLine(bendCorner, endLeadPoint, protectedCells);
                PaintLine(endLeadPoint, endPos, protectedCells);
            }
        }

        private void PaintLine(Vector3Int from, Vector3Int to, HashSet<Vector3Int> protectedCells)
        {
            int xDir = Math.Sign(to.x - from.x);
            for (int x = from.x; ; x += xDir)
            {
                PaintCorridorBrush(new Vector3Int(x, from.y, 0), protectedCells);
                if (x == to.x || xDir == 0) break;
            }

            int yDir = Math.Sign(to.y - from.y);
            for (int y = from.y; ; y += yDir)
            {
                PaintCorridorBrush(new Vector3Int(to.x, y, 0), protectedCells);
                if (y == to.y || yDir == 0) break;
            }
        }

        private void PaintCorridorBrush(Vector3Int center, HashSet<Vector3Int> protectedCells)
        {
            for (int dx = -corridorHalfWidth; dx <= corridorHalfWidth; dx++)
            {
                for (int dy = -corridorHalfWidth; dy <= corridorHalfWidth; dy++)
                {
                    Vector3Int pos = new Vector3Int(center.x + dx, center.y + dy, 0);
                    if (protectedCells != null && protectedCells.Contains(pos))
                        continue;

                    floorTilemap.SetTile(pos, corridorFloorTile);
                }
            }
        }

        private (Vector2Int, Vector2Int) MakeUndirectedPairKey(Vector2Int a, Vector2Int b)
        {
            if (a.x < b.x || (a.x == b.x && a.y <= b.y))
                return (a, b);
            return (b, a);
        }

        private void PlaceTiles(Tilemap targetMap, List<TileData> tileList, Vector3Int offset)
        {
            if (targetMap == null || tileList == null || tileList.Count == 0) return;

            Vector3Int[] positions = new Vector3Int[tileList.Count];
            TileBase[] tiles = new TileBase[tileList.Count];

            for (int i = 0; i < tileList.Count; i++)
            {
                positions[i] = tileList[i].position + offset;
                tiles[i] = tileList[i].tile;
            }

            targetMap.SetTiles(positions, tiles);
        }

        private RoomPresetSO PickRandomPreset(List<RoomPresetSO> primary, List<RoomPresetSO> fallback)
        {
            if (primary != null && primary.Count > 0)
                return primary[_rng.Next(primary.Count)];

            if (fallback != null && fallback.Count > 0)
                return fallback[_rng.Next(fallback.Count)];

            return null;
        }

        private Vector2Int ToGridOffset(DoorDirection dir)
        {
            return dir switch
            {
                DoorDirection.Up => Vector2Int.up,
                DoorDirection.Down => Vector2Int.down,
                DoorDirection.Left => Vector2Int.left,
                DoorDirection.Right => Vector2Int.right,
                _ => Vector2Int.zero
            };
        }

        private DoorDirection GetOpposite(DoorDirection dir)
        {
            return dir switch
            {
                DoorDirection.Up => DoorDirection.Down,
                DoorDirection.Down => DoorDirection.Up,
                DoorDirection.Left => DoorDirection.Right,
                DoorDirection.Right => DoorDirection.Left,
                _ => DoorDirection.None
            };
        }

        private void OnDrawGizmosSelected()
        {
            if (_nodes == null || _nodes.Count == 0) return;

            foreach (var node in _nodes.Values)
            {
                Vector3Int tileOffset = new Vector3Int(
                    node.dungeonCoord.x * roomCellStride.x,
                    node.dungeonCoord.y * roomCellStride.y,
                    0
                );
                Vector3 center = floorTilemap != null
                    ? floorTilemap.CellToWorld(tileOffset + new Vector3Int(roomCellStride.x / 2, roomCellStride.y / 2, 0))
                    : (Vector3)tileOffset;

                Gizmos.color = node.dungeonCoord == Vector2Int.zero ? Color.green : Color.cyan;
                Gizmos.DrawWireCube(center, new Vector3(roomCellStride.x * 0.8f, roomCellStride.y * 0.8f, 0.5f));

                foreach (var conn in node.connections.Keys)
                {
                    Vector2Int nextCoord = node.dungeonCoord + ToGridOffset(conn);
                    Vector3Int nextTileOffset = new Vector3Int(nextCoord.x * roomCellStride.x, nextCoord.y * roomCellStride.y, 0);
                    Vector3 nextCenter = floorTilemap != null
                        ? floorTilemap.CellToWorld(nextTileOffset + new Vector3Int(roomCellStride.x / 2, roomCellStride.y / 2, 0))
                        : (Vector3)nextTileOffset;

                    Gizmos.color = Color.yellow;
                    Gizmos.DrawLine(center, nextCenter);
                }
            }
        }
    }
}