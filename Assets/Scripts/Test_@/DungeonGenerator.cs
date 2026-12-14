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
        [Tooltip("문 타일을 별도 레이어에 찍고 싶다면 지정, 비우면 floorTilemap에 배치")]
        public Tilemap doorTilemap;

        [Header("방 프리셋 풀")]
        public List<RoomPresetSO> startRoomPresets = new List<RoomPresetSO>();
        public List<RoomPresetSO> normalRoomPresets = new List<RoomPresetSO>();
        public List<RoomPresetSO> bossRoomPresets = new List<RoomPresetSO>();
        public List<RoomPresetSO> treasureRoomPresets = new List<RoomPresetSO>();
        public List<RoomPresetSO> shopRoomPresets = new List<RoomPresetSO>();

        [Header("방향별 문 타일 설정")]
        public List<DirectionalDoorTile> directionalDoorTiles = new List<DirectionalDoorTile>();

        [Header("통로(Corridor) 설정")]
        [Tooltip("방과 방 사이를 연결할 바닥 타일")]
        public TileBase corridorFloorTile;
        [Tooltip("0이면 1칸 폭, 1이면 3칸(중심 기준 +-1) 폭으로 통로를 칠함")]
        [Min(0)] public int corridorHalfWidth = 1;

        [Header("던전 생성 규칙")]
        [Min(3)] public int targetRoomCount = 10;
        [Tooltip("인접 방 간 타일맵 셀 간격 (방 크기 이상으로 설정)")]
        public Vector2Int roomCellStride = new Vector2Int(20, 20);
        public int seed = 0;
        public bool randomizeSeedOnGenerate = true;
        public bool clearPreviousOnGenerate = true;

        [Header("런타임 스폰 프리팹 (선택)")]
        public GameObject meleeMonsterPrefab;
        public GameObject chestPrefab;
        public Transform runtimeSpawnRoot;

        private readonly Dictionary<Vector2Int, GeneratedRoomNode> _nodes = new Dictionary<Vector2Int, GeneratedRoomNode>();
        private readonly Dictionary<DoorDirection, TileBase> _doorTileLookup = new Dictionary<DoorDirection, TileBase>();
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
                if (entry.direction != DoorDirection.None && entry.doorTile != null)
                {
                    _doorTileLookup[entry.direction] = entry.doorTile;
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

            // 1. 시작 노드 생성 (0, 0)
            GeneratedRoomNode startNode = new GeneratedRoomNode
            {
                dungeonCoord = Vector2Int.zero,
                preset = startPreset,
                distanceFromStart = 0
            };
            _nodes[Vector2Int.zero] = startNode;

            // 2. 일반 방 확장
            ExpandNormalRooms();

            // 3. 특수 방(보스, 보물, 상점) 배치
            AssignSpecialRooms();

            // 4. 방 타일, 문 타일, 통로 타일, 엔티티 빌드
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

            // 1) 보스방
            GeneratedRoomNode bossCandidate = candidates.Find(n => n.connections.Count == 1) ?? candidates[0];
            RoomPresetSO bossPreset = PickMatchingShapePreset(bossRoomPresets, bossCandidate);
            if (bossPreset != null)
            {
                bossCandidate.preset = bossPreset;
                candidates.Remove(bossCandidate);
            }

            // 2) 보물방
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

            // 3) 상점방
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

            // 방 쌍 (A, B) 통로 중복 생성 방지용 집합
            HashSet<(Vector2Int, Vector2Int)> carvedCorridorPairs = new HashSet<(Vector2Int, Vector2Int)>();

            foreach (var node in _nodes.Values)
            {
                Vector3Int tileOffset = new Vector3Int(
                    node.dungeonCoord.x * roomCellStride.x,
                    node.dungeonCoord.y * roomCellStride.y,
                    0
                );

                // 1. Floor / Deco 타일 배치
                PlaceTiles(floorTilemap, node.preset.floorTiles, tileOffset);
                PlaceTiles(decoTilemap, node.preset.decoTiles, tileOffset);

                // 2. 연결된 방향 문 타일 배치 및 통로 연결
                foreach (var conn in node.connections)
                {
                    DoorDirection dir = conn.Key;
                    GeneratedRoomNode neighborNode = conn.Value;

                    if (node.preset.TryGetDoor(dir, out DoorData doorData))
                    {
                        TileBase doorTile = GetDoorTile(dir);
                        if (doorTile != null)
                        {
                            Tilemap targetDoorMap = doorTilemap != null ? doorTilemap : floorTilemap;
                            targetDoorMap.SetTile(doorData.gridPosition + tileOffset, doorTile);
                        }
                    }

                    // 양방향 연결 (A->B, B->A) 중 한 번만 통로를 생성하도록 정규화 키 사용
                    var pairKey = MakeUndirectedPairKey(node.dungeonCoord, neighborNode.dungeonCoord);
                    if (carvedCorridorPairs.Add(pairKey))
                    {
                        CarveCorridor(node, dir, neighborNode);
                    }
                }

                // 3. 스폰 포인트 엔티티 배치 (시작방 제외)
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

        private void CarveCorridor(GeneratedRoomNode fromNode, DoorDirection dir, GeneratedRoomNode toNode)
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

            int xDir = Math.Sign(endPos.x - startPos.x);
            for (int x = startPos.x; x != endPos.x + xDir; x += xDir)
            {
                PaintCorridorBrush(new Vector3Int(x, startPos.y, 0));
                if (xDir == 0) break;
            }

            int yDir = Math.Sign(endPos.y - startPos.y);
            for (int y = startPos.y; y != endPos.y + yDir; y += yDir)
            {
                PaintCorridorBrush(new Vector3Int(endPos.x, y, 0));
                if (yDir == 0) break;
            }
        }

        private void PaintCorridorBrush(Vector3Int center)
        {
            HashSet<Vector3Int> paintedPositions = new HashSet<Vector3Int>();

            for (int dx = -corridorHalfWidth; dx <= corridorHalfWidth; dx++)
            {
                for (int dy = -corridorHalfWidth; dy <= corridorHalfWidth; dy++)
                {
                    Vector3Int pos = new Vector3Int(center.x + dx, center.y + dy, 0);
                    if (paintedPositions.Add(pos))
                    {
                        floorTilemap.SetTile(pos, corridorFloorTile);
                    }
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

        private TileBase GetDoorTile(DoorDirection dir)
        {
            return _doorTileLookup.TryGetValue(dir, out TileBase tile) ? tile : null;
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