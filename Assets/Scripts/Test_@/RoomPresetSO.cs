using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonSystem
{
    public enum RoomType
    {
        Normal,
        Start,
        Boss,
        Treasure,
        Shop,
        Event
    }

    [Flags]
    public enum DoorDirection
    {
        None = 0,
        Up = 1 << 0,
        Down = 1 << 1,
        Left = 1 << 2,
        Right = 1 << 3
    }

    public enum SpawnPointType
    {
        MonsterMelee,
        MonsterRanged,
        EliteMonster,
        Boss,
        Chest,
        DestructibleProp,
        PlayerStart
    }

    [Serializable]
    public struct TileData
    {
        public Vector3Int position;
        public TileBase tile;
    }

    [Serializable]
    public struct DoorData
    {
        public DoorDirection direction;
        public Vector3Int gridPosition;
    }

    [Serializable]
    public struct SpawnPointData
    {
        public SpawnPointType type;
        public Vector2 localPosition;
        public int waveIndex;
    }

    [CreateAssetMenu(fileName = "NewRoomPreset", menuName = "Dungeon/Room Preset", order = 1)]
    public class RoomPresetSO : ScriptableObject
    {
        [Header("방 기본 정보")]
        public string roomName;
        public RoomType roomType = RoomType.Normal;
        public Vector2Int roomSize;

        [Header("연결성 (비트마스크로 자동 계산됨)")]
        public DoorDirection availableDoors;

        [Header("타일맵 데이터 (벽+바닥 통합 타일셋 기준)")]
        public List<TileData> floorTiles = new List<TileData>();
        public List<TileData> decoTiles = new List<TileData>();

        [Header("엔티티 및 기믹 데이터")]
        public List<DoorData> doors = new List<DoorData>();
        public List<SpawnPointData> spawnPoints = new List<SpawnPointData>();

        public bool HasDoor(DoorDirection dir)
        {
            return (availableDoors & dir) != 0;
        }

        public bool TryGetDoor(DoorDirection dir, out DoorData doorData)
        {
            for (int i = 0; i < doors.Count; i++)
            {
                if (doors[i].direction == dir)
                {
                    doorData = doors[i];
                    return true;
                }
            }
            doorData = default;
            return false;
        }
    }
}