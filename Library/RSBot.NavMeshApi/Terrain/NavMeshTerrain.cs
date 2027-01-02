using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using RSBot.NavMeshApi.Cells;
using RSBot.NavMeshApi.Edges;
using RSBot.NavMeshApi.Extensions;
using RSBot.NavMeshApi.Mathematics;
using RSBot.NavMeshApi.Object;

namespace RSBot.NavMeshApi.Terrain;

public class NavMeshTerrain : NavMesh
{
    public override NavMeshType Type => NavMeshType.Terrain;

    public const int BLOCKS_X = 6;
    public const int BLOCKS_Z = 6;
    public const int BLOCKS_TOTAL = BLOCKS_X * BLOCKS_Z;

    public const int TILES_X = 96;
    public const int TILES_Z = 96;
    public const int TILES_TOTAL = TILES_X * TILES_Z;

    public const int VERTICES_X = TILES_X + 1;
    public const int VERTICES_Z = TILES_Z + 1;
    public const int VERTICES_TOTAL = VERTICES_X * VERTICES_Z;

    public const float Width = TILES_X * NavMeshTile.Width;
    public const float Length = TILES_Z * NavMeshTile.Length;

    private RID _region;

    public List<NavMeshInstObj> Instances { get; set; } = new List<NavMeshInstObj>();
    public List<NavMeshCellQuad> Cells { get; set; } = new List<NavMeshCellQuad>();

    public List<NavMeshEdgeGlobal> GlobalEdges { get; set; } = new List<NavMeshEdgeGlobal>();
    public List<NavMeshEdgeInternal> InternalEdges { get; set; } = new List<NavMeshEdgeInternal>();

    public override RID Region => _region;

    private readonly NavMeshTile[] _tileMap = new NavMeshTile[TILES_TOTAL];
    private readonly float[] _heightMap = new float[VERTICES_TOTAL];
    private readonly NavMeshPlane[] _planeMap = new NavMeshPlane[BLOCKS_TOTAL];

    public NavMeshTerrain(RID region)
    {
        _region = region;
    }

    internal void Load(Stream stream)
    {
        using (var reader = new NavMeshReader(stream))
        {
            var signature = reader.ReadString(12);
            if (signature != "JMXVNVM 1000")
                throw new Exception("Invalid signature");

            var instanceCount = reader.ReadInt16();
            this.Instances.Capacity = instanceCount;
            for (short i = 0; i < instanceCount; i++)
            {
                var instance = new NavMeshInstObj(this);
                instance.Read(reader);
                this.Instances.Add(instance);
            }

            // Cells
            var totalCellCount = reader.ReadInt32();
            var openCellCount = reader.ReadInt32();
            Debug.Assert(totalCellCount >= openCellCount);

            this.Cells.Capacity = totalCellCount;
            for (int i = 0; i < totalCellCount; i++)
            {
                var cell = new NavMeshCellQuad(this, i) { RectangleF = reader.ReadRectangle() };

                instanceCount = reader.ReadByte();
                cell.Instances.Capacity = instanceCount;
                for (int ii = 0; ii < instanceCount; ii++)
                    cell.Instances.Add(this.Instances[reader.ReadInt16()]);

                this.Cells.Add(cell);
            }

            // GlobalEdges
            var globalEdgeCount = reader.ReadInt32();
            this.GlobalEdges.Capacity = globalEdgeCount;
            for (int i = 0; i < globalEdgeCount; i++)
            {
                var edge = new NavMeshEdgeGlobal(this, i);
                edge.Read(reader);

                //edge.Flag |= NavMeshEdgeFlag.Global;

                Debug.Assert(
                    (edge.Flag & NavMeshEdgeFlag.Entrance) == 0,
                    $"Bit5 found in {nameof(NavMeshEdgeGlobal)} #{edge.Index}"
                );
                Debug.Assert(
                    (edge.Flag & NavMeshEdgeFlag.Bit6) == 0,
                    $"Bit6 found in {nameof(NavMeshEdgeGlobal)} #{edge.Index}"
                );

                this.GlobalEdges.Add(edge);
            }

            // InternalEdges
            var internalEdgeCount = reader.ReadInt32();
            this.InternalEdges.Capacity = globalEdgeCount;
            for (int i = 0; i < internalEdgeCount; i++)
            {
                var edge = new NavMeshEdgeInternal(this, i);
                edge.Read(reader);

                //edge.Flag |= NavMeshEdgeFlag.Internal;

                Debug.Assert(
                    (edge.Flag & NavMeshEdgeFlag.Entrance) == 0,
                    $"Bit5 found in {nameof(NavMeshEdgeInternal)} #{edge.Index}"
                );
                Debug.Assert(
                    (edge.Flag & NavMeshEdgeFlag.Bit6) == 0,
                    $"Bit6 found in {nameof(NavMeshEdgeInternal)} #{edge.Index}"
                );

                this.InternalEdges.Add(edge);
            }

            // TileMap
            for (int i = 0; i < TILES_TOTAL; i++)
            {
                // STile layout in the client: WORD cell, WORD unused, DWORD value where the
                // low WORD are the tile flags and the high WORD is the tile2d index.
                var tile = new NavMeshTile { CellIndex = reader.ReadUInt16() };
                reader.ReadUInt16(); // w02 / reserved
                tile.Flag = (NavMeshTileFlag)reader.ReadUInt16();
                tile.TextureID = (short)reader.ReadUInt16();

                if (tile.IsBlocked && tile.CellIndex >= 0 && tile.CellIndex < this.Cells.Count)
                    this.Cells[tile.CellIndex].IsBlocked = true;

                _tileMap[i] = tile;
            }

            // HeightMap
            for (int i = 0; i < VERTICES_TOTAL; i++)
                _heightMap[i] = reader.ReadFloat();

            // SurfaceMap
            for (int i = 0; i < BLOCKS_TOTAL; i++)
                _planeMap[i].Type = (NavMeshPlaneType)reader.ReadByte();

            for (int i = 0; i < BLOCKS_TOTAL; i++)
                _planeMap[i].Height = reader.ReadFloat();

            // Link objects
            foreach (var instance in this.Instances)
            {
                foreach (var linkEdge in instance.LinkEdges.Values)
                {
                    if (linkEdge.EdgeID == -1)
                        continue;

                    var linkedObj = this.Instances[linkEdge.LinkedObjID];

                    linkEdge.LinkedInst = linkedObj;
                    linkEdge.LinkedObjEdge = linkedObj.GetGlobalEdgeByID(linkEdge.LinkedObjEdgeID);
                    linkEdge.Edge = instance.GetGlobalEdgeByID(linkEdge.EdgeID);
                }
            }

            foreach (var edge in this.InternalEdges)
                edge.Link();

            //this.PreprocessInstCellLinks();
        }
    }

    internal void SaveCache(BinaryWriter writer)
    {
        writer.Write(0x5254564E);
        writer.Write(NavMeshCachePaths.FormatVersion);
        writer.Write((ushort)_region);

        writer.Write(this.Instances.Count);
        foreach (var instance in this.Instances)
        {
            writer.Write(instance.ObjectIndexId);
            writer.Write(instance.LocalPosition.X);
            writer.Write(instance.LocalPosition.Y);
            writer.Write(instance.LocalPosition.Z);
            writer.Write(instance.Yaw);
            writer.Write((ushort)instance.ID);
            writer.Write(instance.IsBig);
            writer.Write(instance.IsStruct);
            writer.Write((ushort)instance.Region);
            writer.Write(instance.LinkEdges.Count);
            foreach (var linkEdge in instance.LinkEdges.Values)
            {
                writer.Write(linkEdge.LinkedObjID);
                writer.Write(linkEdge.LinkedObjEdgeID);
                writer.Write(linkEdge.EdgeID);
            }
        }

        var instanceIndices = new Dictionary<NavMeshInstObj, int>();
        for (var i = 0; i < this.Instances.Count; i++)
            instanceIndices[this.Instances[i]] = i;

        writer.Write(this.Cells.Count);
        foreach (var cell in this.Cells)
        {
            writer.Write(cell.RectangleF.Min.X);
            writer.Write(cell.RectangleF.Min.Y);
            writer.Write(cell.RectangleF.Max.X);
            writer.Write(cell.RectangleF.Max.Y);
            writer.Write(cell.Instances.Count);
            foreach (var instance in cell.Instances)
                writer.Write((short)(instanceIndices.TryGetValue(instance, out var index) ? index : -1));
            writer.Write(cell.IsBlocked);
        }

        writer.Write(this.GlobalEdges.Count);
        foreach (var edge in this.GlobalEdges)
        {
            writer.Write(edge.Line.Min.X);
            writer.Write(edge.Line.Min.Z);
            writer.Write(edge.Line.Max.X);
            writer.Write(edge.Line.Max.Z);
            writer.Write((int)edge.Flag);
            writer.Write((byte)edge.SrcSide);
            writer.Write((byte)edge.DstSide);
            writer.Write(edge.SrcCellIndex);
            writer.Write(edge.DstCellIndex);
            writer.Write(edge.SrcMeshIndex);
            writer.Write(edge.DstMeshIndex);
            writer.Write(edge.Normal.X);
            writer.Write(edge.Normal.Y);
            writer.Write(edge.Normal.Z);
        }

        writer.Write(this.InternalEdges.Count);
        foreach (var edge in this.InternalEdges)
        {
            writer.Write(edge.Line.Min.X);
            writer.Write(edge.Line.Min.Z);
            writer.Write(edge.Line.Max.X);
            writer.Write(edge.Line.Max.Z);
            writer.Write((int)edge.Flag);
            writer.Write((byte)edge.SrcSide);
            writer.Write((byte)edge.DstSide);
            writer.Write(edge.SrcCellIndex);
            writer.Write(edge.DstCellIndex);
            writer.Write(edge.Normal.X);
            writer.Write(edge.Normal.Y);
            writer.Write(edge.Normal.Z);
        }

        for (var i = 0; i < TILES_TOTAL; i++)
        {
            var tile = _tileMap[i];
            writer.Write(tile.CellIndex);
            writer.Write((short)tile.Flag);
            writer.Write(tile.TextureID);
        }
        for (var i = 0; i < VERTICES_TOTAL; i++)
            writer.Write(_heightMap[i]);
        for (var i = 0; i < BLOCKS_TOTAL; i++)
        {
            writer.Write((byte)_planeMap[i].Type);
            writer.Write(_planeMap[i].Height);
        }
    }

    internal void LoadCache(BinaryReader reader)
    {
        var magic = reader.ReadInt32();
        if (magic != 0x5254564E)
            throw new InvalidDataException("Invalid navmesh terrain cache.");
        var version = reader.ReadInt32();
        if (version != NavMeshCachePaths.FormatVersion)
            throw new InvalidDataException("Unsupported navmesh terrain cache version.");

        _region = new RID(reader.ReadUInt16());
        this.Instances.Clear();
        this.Cells.Clear();
        this.GlobalEdges.Clear();
        this.InternalEdges.Clear();

        var instanceCount = reader.ReadInt32();
        this.Instances.Capacity = instanceCount;
        for (var i = 0; i < instanceCount; i++)
        {
            var objectIndex = reader.ReadInt32();
            var localPosition = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var yaw = reader.ReadSingle();
            var id = reader.ReadUInt16();
            var isBig = reader.ReadBoolean();
            var isStruct = reader.ReadBoolean();
            var instRegion = reader.ReadUInt16();
            var linkCount = reader.ReadInt32();
            NavMeshManager.TryGetNavMeshObj(objectIndex, out var navMeshObj);
            var localToWorld = Matrix4x4.CreateRotationY(-yaw) * Matrix4x4.CreateTranslation(localPosition);
            Matrix4x4.Invert(localToWorld, out var worldToLocal);
            var instance = new NavMeshInstObj(this)
            {
                ObjectIndexId = objectIndex,
                NavMeshObj = navMeshObj,
                LocalPosition = localPosition,
                Yaw = yaw,
                ID = id,
                IsBig = isBig,
                IsStruct = isStruct,
                Region = instRegion,
                WorldUID = (instRegion << 16) | id,
                LocalToWorld = localToWorld,
                WorldToLocal = worldToLocal,
            };
            for (var ii = 0; ii < linkCount; ii++)
            {
                var link = new NavMeshLinkEdge
                {
                    LinkedObjID = reader.ReadInt16(),
                    LinkedObjEdgeID = reader.ReadInt16(),
                    EdgeID = reader.ReadInt16(),
                };
                instance.LinkEdges[link.EdgeID] = link;
            }
            this.Instances.Add(instance);
        }

        var cellCount = reader.ReadInt32();
        this.Cells.Capacity = cellCount;
        for (var i = 0; i < cellCount; i++)
        {
            var min = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            var max = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            var cell = new NavMeshCellQuad(this, i) { RectangleF = new RectangleF(min, max) };
            var cellInstanceCount = reader.ReadInt32();
            cell.Instances.Capacity = cellInstanceCount;
            for (var ii = 0; ii < cellInstanceCount; ii++)
            {
                var instanceIndex = reader.ReadInt16();
                if (instanceIndex >= 0 && instanceIndex < this.Instances.Count)
                    cell.Instances.Add(this.Instances[instanceIndex]);
            }
            cell.IsBlocked = reader.ReadBoolean();
            this.Cells.Add(cell);
        }

        var globalEdgeCount = reader.ReadInt32();
        this.GlobalEdges.Capacity = globalEdgeCount;
        for (var i = 0; i < globalEdgeCount; i++)
        {
            var minX = reader.ReadSingle();
            var minZ = reader.ReadSingle();
            var maxX = reader.ReadSingle();
            var maxZ = reader.ReadSingle();
            var edge = new NavMeshEdgeGlobal(this, i)
            {
                Line = new LineF(new Vector3(minX, 0f, minZ), new Vector3(maxX, 0f, maxZ)),
                Flag = (NavMeshEdgeFlag)reader.ReadInt32(),
                SrcSide = (NavMeshCellSide)reader.ReadByte(),
                DstSide = (NavMeshCellSide)reader.ReadByte(),
                SrcCellIndex = reader.ReadInt16(),
                DstCellIndex = reader.ReadInt16(),
                SrcMeshIndex = reader.ReadInt16(),
                DstMeshIndex = reader.ReadInt16(),
                Normal = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            };
            this.GlobalEdges.Add(edge);
        }

        var internalEdgeCount = reader.ReadInt32();
        this.InternalEdges.Capacity = internalEdgeCount;
        for (var i = 0; i < internalEdgeCount; i++)
        {
            var minX = reader.ReadSingle();
            var minZ = reader.ReadSingle();
            var maxX = reader.ReadSingle();
            var maxZ = reader.ReadSingle();
            var edge = new NavMeshEdgeInternal(this, i)
            {
                Line = new LineF(new Vector3(minX, 0f, minZ), new Vector3(maxX, 0f, maxZ)),
                Flag = (NavMeshEdgeFlag)reader.ReadInt32(),
                SrcSide = (NavMeshCellSide)reader.ReadByte(),
                DstSide = (NavMeshCellSide)reader.ReadByte(),
                SrcCellIndex = reader.ReadInt16(),
                DstCellIndex = reader.ReadInt16(),
                Normal = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            };
            this.InternalEdges.Add(edge);
        }

        for (var i = 0; i < TILES_TOTAL; i++)
        {
            var tile = new NavMeshTile
            {
                CellIndex = reader.ReadInt32(),
                Flag = (NavMeshTileFlag)reader.ReadInt16(),
                TextureID = reader.ReadInt16(),
            };
            _tileMap[i] = tile;
            if (tile.IsBlocked && tile.CellIndex >= 0 && tile.CellIndex < this.Cells.Count)
                this.Cells[tile.CellIndex].IsBlocked = true;
        }
        for (var i = 0; i < VERTICES_TOTAL; i++)
            _heightMap[i] = reader.ReadSingle();
        for (var i = 0; i < BLOCKS_TOTAL; i++)
        {
            _planeMap[i].Type = (NavMeshPlaneType)reader.ReadByte();
            _planeMap[i].Height = reader.ReadSingle();
        }

        foreach (var instance in this.Instances)
        {
            foreach (var linkEdge in instance.LinkEdges.Values)
            {
                if (linkEdge.EdgeID == -1)
                    continue;
                if (linkEdge.LinkedObjID < 0 || linkEdge.LinkedObjID >= this.Instances.Count)
                    continue;
                var linkedObj = this.Instances[linkEdge.LinkedObjID];
                linkEdge.LinkedInst = linkedObj;
                linkEdge.LinkedObjEdge = linkedObj.GetGlobalEdgeByID(linkEdge.LinkedObjEdgeID);
                linkEdge.Edge = instance.GetGlobalEdgeByID(linkEdge.EdgeID);
            }
        }

        foreach (var edge in this.InternalEdges)
            edge.Link();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public NavMeshTile GetTile(int x, int z) => this.GetTile((z * TILES_Z) + x);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public NavMeshTile GetTile(int index) => _tileMap[index];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float GetHeight(int x, int z) => this.GetHeight((z * VERTICES_Z) + x);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float GetHeight(int index) => _heightMap[index];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private NavMeshPlane GetPlane(int xBlock, int zBlock) => this.GetPlane((zBlock * BLOCKS_Z) + xBlock);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private NavMeshPlane GetPlane(int index) => _planeMap[index];

    public override NavMeshCell ResolveCellAndHeight(ref Vector3 vPos)
    {
        if (!this.ResolveCellAndHeight(vPos, out var resolved, out var cell, out _))
            return null;
        vPos = resolved;
        return cell;
    }

    /// <summary>
    /// Client-equivalent ResolveCell (CRTNavMeshTerrain::vf03): resolves the terrain or object
    /// cell at the requested position, applies the exact client height rule, and rejects blocked
    /// terrain tiles when no object cell is selected.
    /// </summary>
    public bool ResolveCellAndHeight(
        Vector3 input,
        out Vector3 resolved,
        out NavMeshCell cell,
        out NavMeshInstObj instance
    )
    {
        resolved = input;
        cell = null;
        instance = null;

        if (input.X < 0.0f || input.X >= Width || input.Z < 0.0f || input.Z >= Length)
            return false;

        var saved = input;
        if (!this.TryFindHeight(ref saved))
            return false;

        var tile = this.GetTile((int)(saved.X / NavMeshTile.Width), (int)(saved.Z / NavMeshTile.Length));
        if (tile.CellIndex < 0 || tile.CellIndex >= this.Cells.Count)
            return false;
        var quad = this.Cells[tile.CellIndex];

        var originalY = input.Y;
        var bestDY = saved.Y - originalY;
        var selectedPos = input;

        foreach (var inst in quad.Instances)
        {
            if (inst?.NavMeshObj == null)
                continue;
            var objectTest = input;
            if (!inst.TryGetNavMeshCell(ref objectTest, out var objectCell))
                continue;

            var dy = objectTest.Y - originalY;
            if (MathF.Abs(dy) < MathF.Abs(bestDY))
            {
                bestDY = dy;
                cell = objectCell;
                instance = inst;
                selectedPos = objectTest;
            }
        }

        if (instance == null)
        {
            selectedPos = saved;
            cell = quad;
        }

        resolved = new Vector3(selectedPos.X, bestDY + originalY, selectedPos.Z);

        if (instance == null && (tile.Flag & NavMeshTileFlag.Blocked) != 0)
        {
            cell = null;
            return false;
        }

        return cell != null;
    }

    /// <summary>
    /// Client-equivalent CRTNavMeshTerrain::GetTileValue: the low 16-bit tile flags of the tile
    /// containing the position.
    /// </summary>
    public int GetTileValue(Vector3 vPos)
    {
        var x = Math.Clamp((int)(vPos.X / NavMeshTile.Width), 0, TILES_X - 1);
        var z = Math.Clamp((int)(vPos.Z / NavMeshTile.Length), 0, TILES_Z - 1);
        return (int)this.GetTile(x, z).Flag;
    }

    public bool IsTileBlocked(Vector3 vPos)
    {
        var x = Math.Clamp((int)(vPos.X / NavMeshTile.Width), 0, TILES_X - 1);
        var z = Math.Clamp((int)(vPos.Z / NavMeshTile.Length), 0, TILES_Z - 1);
        return this.GetTile(x, z).IsBlocked;
    }

    private double EvaluateBaseHeight(float x, float z)
    {
        var nX = (int)(x / 20.0);
        var nZ = (int)(z / 20.0);
        var nIndex = nX + (VERTICES_Z * nZ);
        var fU = (float)((x - (double)nX * 20.0) / 20.0);
        var fV = (float)((z - (double)nZ * 20.0) / 20.0);
        var fH00 = _heightMap[nIndex];
        var fH01 = _heightMap[nIndex + VERTICES_Z];
        var fH11 = _heightMap[nIndex + VERTICES_Z + 1];
        var fH10 = _heightMap[nIndex + 1];
        double dU = fU;
        double dV = fV;
        double dA;
        double dB;
        if ((nX % 2) == (nZ % 2))
        {
            if (dV < dU)
            {
                dA = (1.0 - dU) * (fH00 - fH10);
                dB = dV * (fH11 - fH10) + fH10;
            }
            else
            {
                dB = dV * (fH01 - fH00) + fH00;
                dA = dU * (fH11 - fH01);
            }
        }
        else if (1.0 - dV < dU)
        {
            dA = (1.0 - dU) * (fH01 - fH11) + fH10;
            dB = dV * (fH11 - fH10);
        }
        else
        {
            dA = (1.0 - dU) * (fH00 - fH10);
            dB = dV * (fH01 - fH00) + fH10;
        }
        return dA + dB;
    }

    public bool TryFindHeight(ref Vector3 vPos)
    {
        if (vPos.X < 0.0f || vPos.X >= Width || vPos.Z < 0.0f || vPos.Z >= Length)
            return false;

        vPos.Y = (float)EvaluateBaseHeight(vPos.X, vPos.Z);
        var nBlock = BLOCKS_Z * ((int)(vPos.Z / NavMeshTile.Length) / 16) + ((int)(vPos.X / NavMeshTile.Width) / 16);
        var block = _planeMap[nBlock];
        if (((byte)block.Type & 2) != 0 && block.Height > vPos.Y)
            vPos.Y = block.Height;
        return true;
    }

    public bool TryFindHeightNoSurface(ref Vector3 vPos)
    {
        if (vPos.X < 0.0f || vPos.X >= Width || vPos.Z < 0.0f || vPos.Z >= Length)
            return false;

        vPos.Y = (float)EvaluateBaseHeight(vPos.X, vPos.Z);
        return true;
    }

    public override bool ResolveCellAndHeight(NavMeshTransform position)
    {
        if (!this.ResolveCellAndHeight(position.Offset, out var resolved, out var cell, out var instance))
        {
            position.Cell = null;
            position.Instance = null;
            return false;
        }

        position.Cell = cell;
        position.Instance = instance;
        position.Offset = new Vector3(position.Offset.X, resolved.Y, position.Offset.Z);
        return true;
    }

    public override NavMeshCell GetNavMeshCell(int index)
    {
        if (index < 0 || index >= this.Cells.Count)
            return null;

        return this.Cells[index];
    }

    private NavMeshHitResult GetCellIntersection(
        in LineF line,
        NavMeshCellQuad curCell,
        NavMeshCellQuad prevCell,
        out NavMeshRaycastHit hit
    )
    {
        var direction = line.GetDirection();

        foreach (var edge in curCell.Edges)
        {
            // Optimize using cardinal direction
            var side = edge.GetSide(curCell);
            if (side == NavMeshCellSide.North && (direction & CardinalDirection.North) == 0)
                continue;

            if (side == NavMeshCellSide.East && (direction & CardinalDirection.East) == 0)
                continue;

            if (side == NavMeshCellSide.South && (direction & CardinalDirection.South) == 0)
                continue;

            if (side == NavMeshCellSide.West && (direction & CardinalDirection.West) == 0)
                continue;

            if (edge.Intersects(line, out Vector3 point))
            {
                var remoteCell = edge.GetRemoteCell(curCell);
                if (remoteCell == prevCell)
                    continue;

                hit = new NavMeshRaycastHit
                {
                    Region = this.Region,
                    Position = point,
                    Cell = curCell,
                    Edge = edge,
                };
                return NavMeshHitResult.Terrain;
            }
        }

        hit = null;
        return NavMeshHitResult.None;
    }

    private NavMeshHitResult GetInstanceIntersection(in LineF line, NavMeshCellQuad curCell, out NavMeshRaycastHit? hit)
    {
        NavMeshEdge? hitEdge = null;
        NavMeshInst? hitInstance = null;
        Vector3 hitPoint = Vector3.Zero;
        float hitDistanceSqrt = float.PositiveInfinity;

        foreach (var instance in curCell.Instances)
        {
            var obj = instance.NavMeshObj;
            var localLine = instance.WorldToLocal.MultiplyLine(line);

            // do we intersect with the object grids bounding box?
            if (!obj.Grid.Rectangle.Intersects(localLine))
                continue;

            obj.Grid.Raytrace(localLine, (tile) =>
            {
                foreach (var edge in tile.GlobalEdges)
                {
                    // bridges are not considered blocked from outside.
                    if (edge.IsRailing)
                        continue;

                    if (!edge.Intersects(localLine, out Vector3 point))
                        continue;

                    var distanceSqrt = (localLine.Min - point).LengthSquared();
                    if (hitEdge == null || hitDistanceSqrt > distanceSqrt)
                    {
                        hitInstance = instance;
                        hitEdge = edge;
                        hitPoint = point;
                        hitDistanceSqrt = distanceSqrt;
                    }
                }
            });
        }

        // Did we hit anything?
        if (hitEdge == null || hitInstance == null)
        {
            hit = null;
            return NavMeshHitResult.None;
        }

        // transform the hitPoint into world space
        hit = new NavMeshRaycastHit
        {
            Region = this.Region,
            Position = hitInstance.LocalToWorld.MultiplyPoint(hitPoint),
            Edge = hitEdge,
            Cell = curCell,
            Instance = hitInstance,
        };
        return NavMeshHitResult.Object;
    }

    public override NavMeshRaycastResult Raycast(
        NavMeshTransform src,
        NavMeshTransform dst,
        NavMeshRaycastType rayType,
        out NavMeshRaycastHit hit
    )
    {
        if (src.Instance != null)
            return src.Instance.NavMeshObj.Raycast(src, dst, rayType, out hit);

        var line = new LineF(src.Offset, dst.Offset);

        NavMeshCellQuad curCell = src.Cell as NavMeshCellQuad;
        NavMeshCellQuad prevCell = curCell;
        NavMeshCellQuad lastCell = null;

        int sameCellCount = 0;
        int raycastCount = 0;
        const int MAX_ITERATIONS = 500;
        const float HIT_EPS = 1e-4f;
        const float COLLISION_PUSHBACK = 0.05f;

        while (true)
        {
            if (curCell == lastCell)
            {
                if (++sameCellCount > 3)
                {
                    Debug.WriteLine("[Warning] Raycast stuck in same cell");
                    hit = null;
                    return NavMeshRaycastResult.Collision;
                }
            }
            else
            {
                sameCellCount = 0;
                lastCell = curCell;
            }

            if (raycastCount++ > MAX_ITERATIONS)
            {
                Debug.WriteLine($"[Warning] Raycast stuck after {MAX_ITERATIONS} iterations.");
                hit = null;
                return NavMeshRaycastResult.Collision;
            }

            var result = NavMeshHitResult.None;

            // Are we intersecting with objects in this cell?
            result |= this.GetInstanceIntersection(line, curCell, out NavMeshRaycastHit objectHit);

            if ((result & NavMeshHitResult.Object) == 0)
            {
                // Objects are out of the way, we can check if we've reached destination.
                if (curCell == dst.Cell)
                {
                    hit = null;
                    return NavMeshRaycastResult.Reached;
                }
            }

            // Do we have intersections with cells
            result |= this.GetCellIntersection(line, curCell, prevCell, out NavMeshRaycastHit terrainHit);

            if (result == NavMeshHitResult.None)
            {
                hit = null;
                return NavMeshRaycastResult.Reached;
            }

            if ((result & NavMeshHitResult.Any) == NavMeshHitResult.Any)
            {
                Debug.WriteLine("Object & Terrain hit (keeping closest)");

                // We've hit an object edge AND a terrain edge.
                var objectDistSq = (objectHit.Position - line.Min).LengthSquared();
                var terrainDistSq = (terrainHit.Position - line.Min).LengthSquared();

                if (MathF.Abs(objectDistSq - terrainDistSq) < HIT_EPS)
                {
                    result &= ~NavMeshHitResult.Terrain;
                }
                else if (objectDistSq < terrainDistSq)
                {
                    result &= ~NavMeshHitResult.Terrain;
                }
                else
                {
                    result &= ~NavMeshHitResult.Object;
                }
            }

            if ((result & NavMeshHitResult.Object) != 0)
            {
                Debug.WriteLine($"Object hit ({objectHit})");

                // We hit an object edge, is it blocked?
                var isBulletProof = rayType != NavMeshRaycastType.Attack || !objectHit.Edge.IsSiege;
                if (objectHit.Edge.IsBlockedFrom(curCell) && isBulletProof)
                {
                    hit = objectHit;
                    hit.Region = _region;

                    var dir = Vector3.Normalize(line.Max - line.Min);
                    hit.Position -= dir * COLLISION_PUSHBACK;

                    return NavMeshRaycastResult.Collision;
                }

                // Check if we hit an edge with an EventZone
                if ((objectHit.Edge.EventZone.Flag & NavMeshEventZoneFlag.All) != 0)
                {
                    var eventZoneInvoker = objectHit.Instance;
                    var eventZone = objectHit.Edge.EventZone;
                    if (!(NavMeshManager.EventZoneHandler?.Invoke(eventZoneInvoker, eventZone) ?? false))
                    {
                        Debug.WriteLine(
                            $"EventZone ({eventZoneInvoker.NavMeshObj.Events[eventZone.Index]}, {eventZone.Flag}) returned collision."
                        );
                        hit = objectHit;
                        hit.Region = _region;
                        return NavMeshRaycastResult.Collision;
                    }
                }

                // Check if remoteCell has an EventZone
                var remoteCell = (NavMeshCellTri)objectHit.Edge.GetRemoteCell(curCell);
                if ((remoteCell.EventZone.Flag & NavMeshEventZoneFlag.All) != 0)
                {
                    var eventZoneInvoker = objectHit.Instance;
                    var eventZone = remoteCell.EventZone;
                    if (!(NavMeshManager.EventZoneHandler?.Invoke(eventZoneInvoker, eventZone) ?? false))
                    {
                        Debug.WriteLine(
                            $"EventZone ({eventZoneInvoker.NavMeshObj.Events[eventZone.Index]}, {eventZone.Flag}) returned collision."
                        );
                        hit = objectHit;
                        hit.Region = _region;
                        return NavMeshRaycastResult.Collision;
                    }
                }

                // Transition into object if possible.
                src.Instance = objectHit.Instance;
                src.Cell = remoteCell;

                var offset = objectHit.Position;

                offset = Vector3.Transform(offset, objectHit.Instance.WorldToLocal);
                src.Cell.MoveTowardsCenter(ref offset);
                offset = Vector3.Transform(offset, objectHit.Instance.LocalToWorld);

                src.Offset = offset;
                hit = null;
                return NavMeshRaycastResult.Transition;
            }

            if ((result & NavMeshHitResult.Terrain) != 0)
            {
                Debug.WriteLine($"Terrain hit ({terrainHit})");

                // We've hit a terrain edge
                if (terrainHit.Edge.IsBlockedFrom(curCell))
                {
                    hit = terrainHit;
                    hit.Region = _region;

                    var dir = Vector3.Normalize(line.Max - line.Min);
                    hit.Position -= dir * COLLISION_PUSHBACK;

                    return NavMeshRaycastResult.Collision;
                }

                // Transition into neighbor terrain cell if possible
                prevCell = curCell;
                curCell = terrainHit.Edge.GetRemoteCell(curCell) as NavMeshCellQuad;
                if (curCell.NavMesh == this) // cell is within this navmesh
                    continue;

                src.Instance = null;
                src.Cell = curCell;
                src.Region = curCell.NavMesh.Region;
                src.Offset = terrainHit.Position;
                src.Break();
                curCell.RectangleF.MoveTowardsCenter(ref src.Offset);
                hit = null;
                return NavMeshRaycastResult.Transition;
            }
        }
    }
}
