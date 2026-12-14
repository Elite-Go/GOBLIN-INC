using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonSystem
{
    [ExecuteAlways]
    public class RoomAuthoring : MonoBehaviour
    {
        [Header("타겟 데이터 (비워두고 Save 누르면 자동 생성)")]
        public RoomPresetSO targetPreset;
        public string saveFolderPath = "Assets/Data/RoomPresets";

        [Header("방 메타데이터")]
        public RoomType roomType = RoomType.Normal;

        [Header("타일맵 참조")]
        public Tilemap floorTilemap;
        public Tilemap decoTilemap;
        public Tilemap doorTilemap;

        [Header("마커 부모 오브젝트 (선택 사항)")]
        public Transform markersRoot;

        [HideInInspector] public List<DoorData> editorDoors = new List<DoorData>();
        [HideInInspector] public List<SpawnPointData> editorSpawnPoints = new List<SpawnPointData>();

        public void ClearAll()
        {
            if (floorTilemap != null) floorTilemap.ClearAllTiles();
            if (decoTilemap != null) decoTilemap.ClearAllTiles();
            if (doorTilemap != null) doorTilemap.ClearAllTiles();
            editorDoors.Clear();
            editorSpawnPoints.Clear();
            targetPreset = null;
        }

        private void OnDrawGizmos()
        {
            if (floorTilemap != null)
            {
                floorTilemap.CompressBounds();
                BoundsInt bounds = floorTilemap.cellBounds;
                Vector3 min = floorTilemap.CellToWorld(bounds.min);
                Vector3 max = floorTilemap.CellToWorld(bounds.max);
                Vector3 center = (min + max) * 0.5f;
                Vector3 size = max - min;

                Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.5f);
                Gizmos.DrawWireCube(center, size);
            }

            if (editorDoors != null && floorTilemap != null)
            {
                foreach (var door in editorDoors)
                {
                    Vector3 worldPos = floorTilemap.GetCellCenterWorld(door.gridPosition);
                    Gizmos.color = new Color(0f, 1f, 0.3f, 0.7f);
                    Gizmos.DrawCube(worldPos, Vector3.one * 0.8f);

                    Vector3 dirVec = GetDirectionVector(door.direction);
                    Gizmos.color = Color.yellow;
                    Gizmos.DrawRay(worldPos, dirVec * 1.2f);
                }
            }

            if (editorSpawnPoints != null)
            {
                foreach (var sp in editorSpawnPoints)
                {
                    Vector3 worldPos = transform.TransformPoint(sp.localPosition);
                    Gizmos.color = GetSpawnColor(sp.type);
                    Gizmos.DrawSphere(worldPos, 0.35f);
                }
            }
        }

        private Vector3 GetDirectionVector(DoorDirection dir)
        {
            return dir switch
            {
                DoorDirection.Up => Vector3.up,
                DoorDirection.Down => Vector3.down,
                DoorDirection.Left => Vector3.left,
                DoorDirection.Right => Vector3.right,
                _ => Vector3.zero
            };
        }

        private Color GetSpawnColor(SpawnPointType type)
        {
            return type switch
            {
                SpawnPointType.MonsterMelee => new Color(1f, 0.2f, 0.2f, 0.85f),
                SpawnPointType.MonsterRanged => new Color(1f, 0.5f, 0f, 0.85f),
                SpawnPointType.EliteMonster => new Color(0.8f, 0f, 1f, 0.85f),
                SpawnPointType.Boss => Color.magenta,
                SpawnPointType.Chest => Color.yellow,
                SpawnPointType.DestructibleProp => Color.cyan,
                SpawnPointType.PlayerStart => Color.green,
                _ => Color.white
            };
        }
    }
}