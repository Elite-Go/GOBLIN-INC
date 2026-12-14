using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonSystem
{
    public class RoomSpawner : MonoBehaviour
    {
        [Header("런타임 타일맵 참조")]
        public Tilemap runtimeFloorMap;
        public Tilemap runtimeDecoMap;

        [Header("프리팹 매핑")]
        public GameObject doorPrefab;
        public GameObject meleeMonsterPrefab;
        public GameObject chestPrefab;

        public void SpawnRoom(RoomPresetSO preset, Vector3Int gridOffset)
        {
            PlaceTiles(runtimeFloorMap, preset.floorTiles, gridOffset);
            PlaceTiles(runtimeDecoMap, preset.decoTiles, gridOffset);

            foreach (var door in preset.doors)
            {
                Vector3 worldPos = runtimeFloorMap.GetCellCenterWorld(door.gridPosition + gridOffset);
                if (doorPrefab != null)
                {
                    Instantiate(doorPrefab, worldPos, Quaternion.identity, transform);
                }
            }

            Vector3 roomWorldOrigin = runtimeFloorMap.CellToWorld(gridOffset);
            foreach (var sp in preset.spawnPoints)
            {
                Vector3 spawnWorldPos = roomWorldOrigin + (Vector3)sp.localPosition;
                if (sp.type == SpawnPointType.MonsterMelee && meleeMonsterPrefab != null)
                {
                    Instantiate(meleeMonsterPrefab, spawnWorldPos, Quaternion.identity, transform);
                }
                else if (sp.type == SpawnPointType.Chest && chestPrefab != null)
                {
                    Instantiate(chestPrefab, spawnWorldPos, Quaternion.identity, transform);
                }
            }
        }

        private void PlaceTiles(Tilemap targetMap, System.Collections.Generic.List<TileData> tileList, Vector3Int offset)
        {
            if (targetMap == null || tileList.Count == 0) return;

            Vector3Int[] positions = new Vector3Int[tileList.Count];
            TileBase[] tiles = new TileBase[tileList.Count];

            for (int i = 0; i < tileList.Count; i++)
            {
                positions[i] = tileList[i].position + offset;
                tiles[i] = tileList[i].tile;
            }

            targetMap.SetTiles(positions, tiles);
        }
    }
}