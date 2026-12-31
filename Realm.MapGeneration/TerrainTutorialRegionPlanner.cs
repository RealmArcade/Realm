using System;
using System.Collections.Generic;
using System.IO;
using Realm.Shared.Terrain;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialRegionPlanner
{
	private const float HeightTolerance = 0.345f;
	private const float HeightStep = 0.5f;
	private const int MaximumHeightBlockSpan = 20;
	private const int HeightTileCells = 128;
	private const float ContinuousStrength = 10f;
	private const float BlankPathingCode = 44f;

	private class PlannerContext
	{
		public MapFolderTerrain Target = null!;
		public TerrainEditState State = null!;
		public TerrainTutorialTimeline Timeline = null!;
		public int Width;
		public int Depth;
		public int Stride;
		public int VertexCount;
		public int CellCount;
		public float[] TargetHeights = Array.Empty<float>();
		public int[] TargetGround = Array.Empty<int>();
		public int[] TargetCliff = Array.Empty<int>();
		public byte[] TargetWaterModes = Array.Empty<byte>();
		public byte[] TargetWaterProfiles = Array.Empty<byte>();
		public float[] TargetWaterFields = Array.Empty<float>();
		public byte[] TargetPathing = Array.Empty<byte>();
		public bool[] GroundVisible = Array.Empty<bool>();
		public bool[] CliffVisible = Array.Empty<bool>();
		public int DefaultGround;
		public int DefaultCliff;
		public int MaximumTicksPerEvent;
		public PatchOrderGuard PatchGuard = new PatchOrderGuard();
	}

	private class PatchOrderGuard
	{
		public string LastTool = string.Empty;
		public double LastX = double.NaN;
		public double LastZ;
		public int DirectionX;
		public int DirectionZ;
		public int RunLength;

		public bool WouldContinue(string tool, double x, double z)
		{
			if (LastTool != tool || double.IsNaN(LastX) || RunLength < 7)
			{
				return false;
			}

			GetGridUnitStep(x - LastX, z - LastZ, out int stepX, out int stepZ);
			return (stepX != 0 || stepZ != 0) && stepX == DirectionX && stepZ == DirectionZ;
		}

		public void Record(string tool, double x, double z)
		{
			GetGridUnitStep(x - LastX, z - LastZ, out int stepX, out int stepZ);
			if (LastTool == tool && double.IsNaN(LastX))
			{
				stepX = 0;
				stepZ = 0;
			}

			if (stepX != 0 || stepZ != 0)
			{
				if (LastTool == tool && stepX == DirectionX && stepZ == DirectionZ && RunLength > 0)
				{
					RunLength++;
				}
				else
				{
					DirectionX = stepX;
					DirectionZ = stepZ;
					RunLength = 1;
				}
			}
			else
			{
				DirectionX = 0;
				DirectionZ = 0;
				RunLength = 0;
			}

			LastTool = tool;
			LastX = x;
			LastZ = z;
		}

		private static void GetGridUnitStep(double deltaX, double deltaZ, out int stepX, out int stepZ)
		{
			stepX = 0;
			stepZ = 0;
			if (Math.Abs(Math.Abs(deltaX) - 1.0) < 0.01 && Math.Abs(deltaZ) < 0.01)
			{
				stepX = Math.Sign(deltaX);
			}
			else if (Math.Abs(Math.Abs(deltaZ) - 1.0) < 0.01 && Math.Abs(deltaX) < 0.01)
			{
				stepZ = Math.Sign(deltaZ);
			}
		}
	}

	private static void EmitPatch(PlannerContext context, TerrainToolCall call, TerrainEditDelta delta, string dragPhase = "", string pseudoTool = "")
	{
		bool emitted = context.Timeline.EmitPatch(call, delta, dragPhase, pseudoTool);
		if (!emitted)
		{
			return;
		}

		double gridX = call.WorldX / TerrainToolMath.QuadSize + context.Width * 0.5;
		double gridZ = call.WorldZ / TerrainToolMath.QuadSize + context.Depth * 0.5;
		context.PatchGuard.Record(call.Tool, gridX, gridZ);
	}

	private class HeightBlockPlan
	{
		public int CellX;
		public int CellZ;
		public int Span;
		public float Level;
		public int GroundSwatch = -1;
	}

	public static TerrainTutorialReplay BuildReplay(MapFolderTerrain target, string mapName, int apm, double playbackSpeed)
	{
		int clampedApm = Math.Clamp(apm, 30, 400);
		double actionDuration = Math.Max(0.05, 60.0 / clampedApm);
		double clampedPlaybackSpeed = Math.Clamp(playbackSpeed, 0.15, 20.0);
		PlannerContext context = CreateContext(target, mapName, clampedApm, actionDuration, clampedPlaybackSpeed);
		BuildHeights(context);
		BuildTextures(context);
		BuildWater(context);
		BuildProps(context);
		BuildPathing(context);
		context.Timeline.Finish();
		return context.Timeline.Replay;
	}

	private static PlannerContext CreateContext(MapFolderTerrain target, string mapName, int apm, double actionDuration, double playbackSpeed)
	{
		int width = target.Width;
		int depth = target.Depth;
		int stride = width + 1;
		int vertexCount = stride * (depth + 1);
		int cellCount = width * depth;
		(int defaultGround, int defaultCliff) = TerrainHiddenDataFileCleaner.ResolveDefaultSwatchIndices(target);
		var state = new TerrainEditState
		{
			Width = width,
			Depth = depth,
			Heights = new float[vertexCount],
			GroundMaterials = CreateFilledArray(vertexCount, defaultGround),
			CliffMaterials = CreateFilledArray(vertexCount, defaultCliff),
			WaterModes = new byte[cellCount],
			WaterProfiles = new byte[cellCount],
			WaterFields = new float[cellCount],
			PathingCodes = new byte[cellCount]
		};
		Array.Fill(state.PathingCodes, (byte)BlankPathingCode);
		var timeline = new TerrainTutorialTimeline(state, mapName, apm, playbackSpeed, defaultGround, defaultCliff);
		var context = new PlannerContext
		{
			Target = target,
			State = state,
			Timeline = timeline,
			Width = width,
			Depth = depth,
			Stride = stride,
			VertexCount = vertexCount,
			CellCount = cellCount,
			TargetHeights = FitFloatArray(target.VertexHeights, vertexCount, 0f),
			TargetGround = FitIntArray(target.SplatIndices, vertexCount, defaultGround),
			TargetCliff = FitIntArray(target.CliffSplatIndices, vertexCount, defaultCliff),
			TargetWaterModes = FitByteArray(target.WaterModes, cellCount, 0),
			TargetWaterProfiles = FitByteArray(target.WaterProfileIndices, cellCount, 0),
			TargetWaterFields = FitFloatArray(target.WaterSurfaceHeights, cellCount, 0f),
			TargetPathing = FitByteArray(target.PathingCodes, cellCount, (byte)BlankPathingCode),
			GroundVisible = FitBoolArray(target.GroundVertexVisible, vertexCount, true),
			CliffVisible = FitBoolArray(target.CliffVertexVisible, vertexCount, true),
			DefaultGround = defaultGround,
			DefaultCliff = defaultCliff,
			MaximumTicksPerEvent = Math.Clamp((int)Math.Round(actionDuration * 60.0), 1, 15)
		};
		return context;
	}

	private static TerrainToolCall CreateHeightBlockCall(PlannerContext context, HeightBlockPlan plan, bool groundUniform, int groundSwatch)
	{
		return new TerrainToolCall
		{
			Tool = "Height",
			BrushRadius = plan.Span,
			BrushStrength = 0.5f,
			Square = true,
			ExactHeight = plan.Level,
			BlockMode = false,
			BlockLevelHeight = 2f,
			PaintChannel = groundUniform ? "Ground" : "None",
			GroundSwatchIndex = groundSwatch,
			CliffSwatchIndex = context.DefaultCliff,
			WorldX = TerrainToolMath.BlockWorldX(plan.CellX, plan.Span, context.Width),
			WorldY = 0f,
			WorldZ = TerrainToolMath.BlockWorldZ(plan.CellZ, plan.Span, context.Depth)
		};
	}

	private static int[] CreateFilledArray(int length, int value)
	{
		var array = new int[length];
		Array.Fill(array, value);
		return array;
	}

	private static float[] FitFloatArray(float[] source, int length, float defaultValue)
	{
		var result = new float[length];
		if (defaultValue != 0f)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}

	private static int[] FitIntArray(int[] source, int length, int defaultValue)
	{
		var result = new int[length];
		if (defaultValue != 0)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}

	private static byte[] FitByteArray(byte[] source, int length, byte defaultValue)
	{
		var result = new byte[length];
		if (defaultValue != 0)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}

	private static bool[] FitBoolArray(bool[] source, int length, bool defaultValue)
	{
		var result = new bool[length];
		if (defaultValue)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}
}
