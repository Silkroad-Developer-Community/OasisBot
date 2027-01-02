using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Text;
using RSBot.NavMeshApi.Cells;
using RSBot.NavMeshApi.Edges;
using RSBot.NavMeshApi.Extensions;
using RSBot.NavMeshApi.Mathematics;

namespace RSBot.NavMeshApi.Dungeon;

public class NavMeshDungeon : NavMesh
{
    private RID _region;

    public BoundingBoxF BoundingBox { get; set; }

    private readonly Dictionary<int, NavMeshInstBlock> _blockMap = new Dictionary<int, NavMeshInstBlock>();
    private readonly List<NavMeshInstBlock> _blockList = new List<NavMeshInstBlock>();
    public IEnumerable<NavMeshInstBlock> Blocks => _blockList;

    public DungeonVoxelGrid VoxelGrid { get; set; }

    public override NavMeshType Type => NavMeshType.Dungeon;
    public override RID Region => _region;

    private readonly Dictionary<int, string> _roomStringIDs = new Dictionary<int, string>();
    private readonly Dictionary<int, string> _floorStringIDs = new Dictionary<int, string>();

    public IReadOnlyDictionary<int, string> RoomStringIDs => _roomStringIDs;
    public IReadOnlyDictionary<int, string> FloorStringIDs => _floorStringIDs;

    public NavMeshDungeon(RID region)
    {
        _region = region;
    }

    public void Load(Stream stream)
    {
        using (var reader = new NavMeshReader(stream))
        {
            var signature = reader.ReadString(12);
            if (signature != "JMXVDOF 0101")
                throw new Exception("Invalid signature");

            var header = new
            {
                BlockOffset = reader.ReadInt32(),
                LinkOffset = reader.ReadInt32(),
                VoxelOffset = reader.ReadInt32(),
                GroupOffset = reader.ReadInt32(),
                LabelOffset = reader.ReadInt32(),
                Offset5 = reader.ReadInt32(),
                Offset6 = reader.ReadInt32(),
                BoundingBoxOffset = reader.ReadInt32(),
            };

            // BoundingBox data
            stream.Seek(header.BoundingBoxOffset, SeekOrigin.Begin);
            this.BoundingBox = reader.ReadBoundingBox();

            // Block data
            stream.Seek(header.BlockOffset, SeekOrigin.Begin);
            var dunBlockCount = reader.ReadInt32();
            //_blockMap.Capacity = dunBlockCount;
            for (int i = 0; i < dunBlockCount; i++)
                this.ReadDunBlock(i, stream, reader, this);

            foreach (var block in _blockMap.Values)
                this.LinkBlock(block);

            // Voxel data
            stream.Seek(header.VoxelOffset, SeekOrigin.Begin);
            this.ReadVoxelGrid(reader);

            // Internal Edges
            stream.Seek(header.LinkOffset, SeekOrigin.Begin);
            var iBlockCount = reader.ReadInt32();
            Debug.Assert(_blockList.Count == iBlockCount);

            if (header.LabelOffset != 0)
            {
                stream.Seek(header.LabelOffset, SeekOrigin.Begin);

                var roomCount = reader.ReadInt32();
                for (int i = 0; i < roomCount; i++)
                    _roomStringIDs[i] = reader.ReadString();

                var floorCount = reader.ReadInt32();
                for (int i = 0; i < floorCount; i++)
                    _floorStringIDs[i] = reader.ReadString();
            }
        }
    }

    private void LinkBlock(NavMeshInstBlock block)
    {
        foreach (var edge in block.NavMeshObj.GlobalEdges)
        {
            if (!edge.IsGlobalLinker)
                continue;

            if (edge.IsBlocked) // Why is this not checked in original implementation?!
                continue;

            foreach (var adjecentBlockID in block.ConnectedBlocks)
            {
                var adjecentBlock = _blockMap[adjecentBlockID];
                foreach (var adjecentEdge in adjecentBlock.NavMeshObj.GlobalEdges)
                {
                    if (!adjecentEdge.IsGlobalLinker)
                        continue;

                    if (adjecentEdge.IsBlocked) // Why is this not checked in original implementation?!
                        continue;

                    var line = block.LocalToWorld.MultiplyLine(edge.Line);
                    var adjecentLine = adjecentBlock.LocalToWorld.MultiplyLine(adjecentEdge.Line);
                    if (!line.IsWithinRadius(adjecentLine))
                        continue;

                    block.LinkEdges[edge.Index] = new NavMeshLinkEdge
                    {
                        Edge = edge,
                        EdgeID = (short)edge.Index,
                        LinkedObjID = (short)adjecentBlock.ID,
                        LinkedInst = adjecentBlock,
                        LinkedObjEdge = adjecentEdge,
                        LinkedObjEdgeID = (short)adjecentEdge.Index,
                    };
                }
            }
        }
    }

    private void ReadVoxelGrid(NavMeshReader reader)
    {
        this.VoxelGrid = new DungeonVoxelGrid
        {
            Width = reader.ReadInt32(),
            Height = reader.ReadInt32(),
            Length = reader.ReadInt32(),
        };

        var voxelCount = reader.ReadInt32(); // voxles with data
        for (int i = 0; i < voxelCount; i++)
        {
            var voxel = new DungeonVoxel(reader.ReadInt32());

            var blockCount = reader.ReadInt32();
            for (int ii = 0; ii < blockCount; ii++)
                voxel.AddBlock(_blockList[reader.ReadInt32()]);

            this.VoxelGrid[voxel.ID] = voxel;
        }
    }

    private void ReadDunBlock(int index, Stream stream, NavMeshReader reader, NavMeshDungeon parent)
    {
        var path = reader.ReadString();
        var name = reader.ReadString();

        stream.Seek(4, SeekOrigin.Current);

        var position = reader.ReadVector3();
        var yaw = reader.ReadFloat();
        var isEntrance = reader.ReadInt32();
        var boundingBox = reader.ReadBoundingBox();

        var localToWorld = Matrix4x4.CreateRotationY(-yaw) * Matrix4x4.CreateTranslation(position);
        var result = Matrix4x4.Invert(localToWorld, out var worldToLocal);
        Debug.Assert(result, "Failed to invert localToWorld matrix");

        stream.Seek(20, SeekOrigin.Current);
        var blockHasHeightFog = reader.ReadBoolean();
        if (blockHasHeightFog)
            stream.Seek(16, SeekOrigin.Current);

        var blockHasUnknownVector = reader.ReadBoolean();
        if (blockHasUnknownVector)
            stream.Seek(28, SeekOrigin.Current);

        stream.Seek(reader.ReadInt32(), SeekOrigin.Current); //SeekOverString
        var roomIndex = reader.ReadInt32();
        var floorIndex = reader.ReadInt32();

        var block = new NavMeshInstBlock
        {
            ID = index,
            Region = this.Region,
            Parent = parent,
            NavMeshObj = NavMeshManager.LoadNavMeshObj(path),
            NavMeshObjectPath = path,
            LocalPosition = position,
            LocalToWorld = localToWorld,
            WorldToLocal = worldToLocal,
            BoundingBox = boundingBox,
            Yaw = yaw,
            RoomIndex = roomIndex,
            FloorIndex = floorIndex,
        };

        var connectedBlockCount = reader.ReadInt32();
        for (int i = 0; i < connectedBlockCount; i++)
            block.ConnectedBlocks.Add(reader.ReadInt32());

        var visibleBlockCount = reader.ReadInt32();
        stream.Seek(visibleBlockCount * sizeof(int), SeekOrigin.Current);

        var blockObjCount = reader.ReadInt32();
        var blockColObjCount = reader.ReadInt32();
        Debug.Assert(blockColObjCount <= blockObjCount);
        for (int ii = 0; ii < blockObjCount; ii++)
        {
            //stream.Seek(reader.ReadInt32(), SeekOrigin.Current);
            var blockObjName = reader.ReadString();
            var blockObjPath = reader.ReadString();
            var blockObjPosition = reader.ReadVector3();
            stream.Seek(24, SeekOrigin.Current);
            var blockObjFlag = reader.ReadInt32();
            var blockObjInt = reader.ReadInt32();
            var blockObjRadius = MathF.Sqrt(reader.ReadFloat());
            if ((blockObjFlag & 4) != 0)
                stream.Seek(4, SeekOrigin.Current); // Color

            if ((blockObjFlag & 2) != 0)
            {
                block.ObjectList.Add(
                    new DungeonColObj
                    {
                        Name = blockObjName,
                        Circle = new CircleF(blockObjPosition.ToVector2(), blockObjRadius),
                    }
                );
            }
        }

        var blockLightCount = reader.ReadInt32();
        for (int ii = 0; ii < blockLightCount; ii++)
        {
            stream.Seek(reader.ReadInt32(), SeekOrigin.Current); //SeekOverString
            stream.Seek(60, SeekOrigin.Current);
        }

        _blockList.Add(block);
        _blockMap[index] = block;
    }

    public static bool TryReadMetadata(
        Stream stream,
        out BoundingBoxF boundingBox,
        out IReadOnlyDictionary<int, string> floorLabels
    )
    {
        boundingBox = default;
        var floors = new Dictionary<int, string>();
        floorLabels = floors;
        try
        {
            using var reader = new NavMeshReader(stream, Encoding.ASCII, true);
            if (reader.ReadString(12) != "JMXVDOF 0101")
                return false;
            var offsets = new int[8];
            for (var i = 0; i < offsets.Length; i++)
                offsets[i] = reader.ReadInt32();
            stream.Seek(offsets[7], SeekOrigin.Begin);
            boundingBox = reader.ReadBoundingBox();
            if (offsets[4] > 0)
            {
                stream.Seek(offsets[4], SeekOrigin.Begin);
                var roomCount = reader.ReadInt32();
                for (var i = 0; i < roomCount; i++)
                    reader.ReadString();
                var floorCount = reader.ReadInt32();
                for (var i = 0; i < floorCount; i++)
                    floors[i] = reader.ReadString();
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal void SaveCache(BinaryWriter writer)
    {
        writer.Write(0x55444F4E);
        writer.Write(NavMeshCachePaths.FormatVersion);
        writer.Write((ushort)_region);
        writer.Write(this.BoundingBox.Min.X);
        writer.Write(this.BoundingBox.Min.Y);
        writer.Write(this.BoundingBox.Min.Z);
        writer.Write(this.BoundingBox.Max.X);
        writer.Write(this.BoundingBox.Max.Y);
        writer.Write(this.BoundingBox.Max.Z);

        writer.Write(_blockList.Count);
        foreach (var block in _blockList)
        {
            writer.Write(block.ID);
            writer.Write(block.LocalPosition.X);
            writer.Write(block.LocalPosition.Y);
            writer.Write(block.LocalPosition.Z);
            writer.Write(block.Yaw);
            writer.Write((ushort)block.Region);
            writer.Write(block.FloorIndex);
            writer.Write(block.RoomIndex);
            writer.Write(block.BoundingBox.Min.X);
            writer.Write(block.BoundingBox.Min.Y);
            writer.Write(block.BoundingBox.Min.Z);
            writer.Write(block.BoundingBox.Max.X);
            writer.Write(block.BoundingBox.Max.Y);
            writer.Write(block.BoundingBox.Max.Z);
            writer.Write(block.NavMeshObjectPath ?? string.Empty);
            writer.Write(block.ConnectedBlocks.Count);
            foreach (var connected in block.ConnectedBlocks)
                writer.Write(connected);
            writer.Write(block.ObjectList.Count);
            foreach (var obj in block.ObjectList)
            {
                writer.Write(obj.Name ?? string.Empty);
                writer.Write(obj.Circle.Position.X);
                writer.Write(obj.Circle.Position.Y);
                writer.Write(obj.Circle.Radius);
            }
        }

        var blockIndices = new Dictionary<NavMeshInstBlock, int>();
        for (var i = 0; i < _blockList.Count; i++)
            blockIndices[_blockList[i]] = i;

        var grid = this.VoxelGrid;
        writer.Write(grid?.Width ?? 0);
        writer.Write(grid?.Height ?? 0);
        writer.Write(grid?.Length ?? 0);
        var voxels =
            grid != null
                ? new List<KeyValuePair<DungeonVoxelID, DungeonVoxel>>(grid.Voxels)
                : new List<KeyValuePair<DungeonVoxelID, DungeonVoxel>>();
        writer.Write(voxels.Count);
        foreach (var entry in voxels)
        {
            writer.Write(entry.Key.Value);
            writer.Write(entry.Value.Blocks.Count);
            foreach (var block in entry.Value.Blocks)
                writer.Write(blockIndices.TryGetValue(block, out var index) ? index : -1);
        }

        writer.Write(_roomStringIDs.Count);
        foreach (var entry in _roomStringIDs)
        {
            writer.Write(entry.Key);
            writer.Write(entry.Value ?? string.Empty);
        }
        writer.Write(_floorStringIDs.Count);
        foreach (var entry in _floorStringIDs)
        {
            writer.Write(entry.Key);
            writer.Write(entry.Value ?? string.Empty);
        }
    }

    internal void LoadCache(BinaryReader reader)
    {
        var magic = reader.ReadInt32();
        if (magic != 0x55444F4E)
            throw new InvalidDataException("Invalid navmesh dungeon cache.");
        var version = reader.ReadInt32();
        if (version != NavMeshCachePaths.FormatVersion)
            throw new InvalidDataException("Unsupported navmesh dungeon cache version.");

        _region = new RID(reader.ReadUInt16());
        var bmin = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var bmax = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        this.BoundingBox = new BoundingBoxF(bmin, bmax);

        _blockList.Clear();
        _blockMap.Clear();
        var blockCount = reader.ReadInt32();
        for (var i = 0; i < blockCount; i++)
        {
            var id = reader.ReadInt32();
            var position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var yaw = reader.ReadSingle();
            var region = new RID(reader.ReadUInt16());
            var floorIndex = reader.ReadInt32();
            var roomIndex = reader.ReadInt32();
            var blockMin = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var blockMax = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var path = reader.ReadString();
            var localToWorld = Matrix4x4.CreateRotationY(-yaw) * Matrix4x4.CreateTranslation(position);
            Matrix4x4.Invert(localToWorld, out var worldToLocal);
            var block = new NavMeshInstBlock
            {
                ID = id,
                Region = region,
                Parent = this,
                NavMeshObj = NavMeshManager.LoadNavMeshObj(path),
                NavMeshObjectPath = path,
                LocalPosition = position,
                LocalToWorld = localToWorld,
                WorldToLocal = worldToLocal,
                BoundingBox = new BoundingBoxF(blockMin, blockMax),
                Yaw = yaw,
                FloorIndex = floorIndex,
                RoomIndex = roomIndex,
            };
            var connectedCount = reader.ReadInt32();
            for (var ii = 0; ii < connectedCount; ii++)
                block.ConnectedBlocks.Add(reader.ReadInt32());
            var objCount = reader.ReadInt32();
            for (var ii = 0; ii < objCount; ii++)
            {
                var name = reader.ReadString();
                var position2 = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                var radius = reader.ReadSingle();
                block.ObjectList.Add(new DungeonColObj { Name = name, Circle = new CircleF(position2, radius) });
            }
            _blockList.Add(block);
            _blockMap[id] = block;
        }

        foreach (var block in _blockMap.Values)
            this.LinkBlock(block);

        this.VoxelGrid = new DungeonVoxelGrid
        {
            Width = reader.ReadInt32(),
            Height = reader.ReadInt32(),
            Length = reader.ReadInt32(),
        };
        var voxelCount = reader.ReadInt32();
        for (var i = 0; i < voxelCount; i++)
        {
            var voxel = new DungeonVoxel(reader.ReadInt32());
            var voxelBlockCount = reader.ReadInt32();
            for (var ii = 0; ii < voxelBlockCount; ii++)
            {
                var blockIndex = reader.ReadInt32();
                if (blockIndex >= 0 && blockIndex < _blockList.Count)
                    voxel.AddBlock(_blockList[blockIndex]);
            }
            this.VoxelGrid[voxel.ID] = voxel;
        }

        _roomStringIDs.Clear();
        var roomCount = reader.ReadInt32();
        for (var i = 0; i < roomCount; i++)
        {
            var key = reader.ReadInt32();
            _roomStringIDs[key] = reader.ReadString();
        }
        _floorStringIDs.Clear();
        var floorCount = reader.ReadInt32();
        for (var i = 0; i < floorCount; i++)
        {
            var key = reader.ReadInt32();
            _floorStringIDs[key] = reader.ReadString();
        }
    }

    private DungeonVoxel GetVoxel(Vector3 vPos)
    {
        var vDelta = vPos - this.BoundingBox.Min;
        if (vDelta.X < 0.0f || vDelta.Y < 0.0f || vDelta.Z < 0.0f)
            return null;

        return this.VoxelGrid[vDelta];
    }

    public override NavMeshCell ResolveCellAndHeight(ref Vector3 vPos)
    {
        var voxel = this.GetVoxel(vPos);
        if (voxel == null)
            return null;

        NavMeshCell cell = null;
        //NavMeshInstBlock instance = null;

        var vBlockTest = vPos;
        var y = float.PositiveInfinity;
        var minDeltaHeight = float.PositiveInfinity;

        foreach (var block in voxel.Blocks)
        {
            if (!block.TryGetNavMeshCell(ref vBlockTest, out NavMeshCell blockCell))
                continue;

            var deltaHeight = Math.Abs(vBlockTest.Y - vPos.Y);
            if (deltaHeight < minDeltaHeight)
            {
                minDeltaHeight = deltaHeight;
                y = vBlockTest.Y;
                cell = blockCell;
                //instance = block;
            }
        }

        vPos.Y = y;
        return cell;
    }

    public override bool ResolveCellAndHeight(NavMeshTransform transform)
    {
        var input = transform.Offset;
        var voxel = this.GetVoxel(input);
        if (voxel == null)
            return false;

        var bestDelta = float.PositiveInfinity;
        NavMeshInstBlock bestBlock = null;
        NavMeshCell bestCell = null;
        var bestPosition = input;

        foreach (var block in voxel.Blocks)
        {
            var positionOnBlock = input;
            if (!block.TryGetNavMeshCell(ref positionOnBlock, out NavMeshCell triangle))
                continue;

            var delta = positionOnBlock.Y - input.Y;
            if (MathF.Abs(delta) >= MathF.Abs(bestDelta))
                continue;

            bestDelta = delta;
            bestBlock = block;
            bestCell = triangle;
            bestPosition = positionOnBlock;
        }

        if (bestCell == null)
            return false;

        transform.Instance = bestBlock;
        transform.Cell = bestCell;
        transform.Offset = new Vector3(input.X, bestPosition.Y, input.Z);
        return true;
    }

    private static bool TryGetCollisionObjectIntersection(NavMeshInstBlock block, LineF line, out Vector3 hit)
    {
        var min = line.Min.ToVector2();
        var max = line.Max.ToVector2();

        var distanceSrcToDst = Vector2.Distance(min, max);
        foreach (var obj in block.ObjectList)
        {
            var distanceSrcToObj = Vector2.Distance(min, obj.Circle.Position);
            var distanceDstToObj = Vector2.Distance(max, obj.Circle.Position);
            var closestToObj = MathF.Max(distanceSrcToObj, distanceDstToObj);

            if (distanceSrcToDst + obj.Circle.Radius >= closestToObj)
            {
                // We found the closest circle now check if we collide and where.
                if (!obj.Circle.Intersects(line, out Vector2 intersectionPoint))
                    break;

                hit = intersectionPoint.ToVector3();
                return true;
            }
        }

        hit = Vector3.Zero;
        return false;
    }

    public override NavMeshRaycastResult Raycast(
        NavMeshTransform src,
        NavMeshTransform dst,
        NavMeshRaycastType type,
        out NavMeshRaycastHit hit
    )
    {
        var line = new LineF(src.Offset, dst.Offset);

        var block = (NavMeshInstBlock)src.Instance;
        var blockCell = src.Cell;
        var blockResult = src.Instance.NavMeshObj.Raycast(src, dst, type, out hit);
        Debug.WriteLine($"Block hit = {blockResult} [{hit}]");

        // Check if we hit an object
        if (!TryGetCollisionObjectIntersection(block, line, out var objectHit))
            return blockResult; // no object hit, we're good to leave here.

        // We also hit an object, figure out if it's closer than transition, collison or destination.
        Debug.WriteLine("Object & Block hit");
        var blockHit = blockResult == NavMeshRaycastResult.Reached ? line.Max : hit.Position;
        var distanceToBlockHit = (blockHit - line.Min).LengthSquared();
        var distanceToObjectHitSqrt = (objectHit - line.Min).LengthSquared();
        if (distanceToObjectHitSqrt > distanceToBlockHit)
            return blockResult; // we're good to leave here.

        // Object was closer. Report hit
        Debug.WriteLine("Object was closer");
        hit = new NavMeshRaycastHit()
        {
            Edge = null,
            Cell = blockCell,
            Instance = block,
            Region = this.Region,
            Position = objectHit,
        };
        return NavMeshRaycastResult.Collision;
    }
}
