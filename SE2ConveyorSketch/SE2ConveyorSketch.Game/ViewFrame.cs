using System;
using Keen.VRage.Core;
using Keen.VRage.Library.Mathematics;
using SE2ConveyorSketch.Sketch;

namespace SE2ConveyorSketch.Game;

internal readonly struct ViewFrame
{
	public const double AssumedVerticalFovDeg = 60.0;

	public const double Near = 0.05;

	public readonly Vector3D CamPos;

	public readonly Vector3 Right;

	public readonly Vector3 Up;

	public readonly Vector3 Forward;

	public readonly Vector3D GridPos;

	public readonly Quaternion GridRot;

	public readonly double W;

	public readonly double H;

	public readonly double TanV;

	public readonly double TanH;

	public ViewFrame(WorldTransform cam, WorldTransform grid, double w, double h)
	{
		CamPos = cam.Position;
		Right = Vector3.Transform(Vector3.UnitX, cam.Orientation);
		Up = Vector3.Transform(Vector3.UnitY, cam.Orientation);
		Forward = Vector3.Transform(-Vector3.UnitZ, cam.Orientation);
		GridPos = grid.Position;
		GridRot = grid.Orientation;
		W = w;
		H = h;
		TanV = Math.Tan(Math.PI / 6.0);
		TanH = TanV * (w / Math.Max(1.0, h));
	}

	public (double R, double U, double F) ToCamera(Vec3 cells)
	{
		Vector3 value = new Vector3(cells.X * 0.25f, cells.Y * 0.25f, cells.Z * 0.25f);
		Vector3 vector = (Vector3)ILSpyHelper_AsRefReadOnly(GridPos + (Vector3D)Vector3.Transform(value, GridRot) - CamPos);
		return (R: Vector3.Dot(vector, Right), U: Vector3.Dot(vector, Up), F: Vector3.Dot(vector, Forward));
		static ref readonly T ILSpyHelper_AsRefReadOnly<T>(in T temp)
		{
			//ILSpy generated this function to help ensure overload resolution can pick the overload using 'in'
			return ref temp;
		}
	}

	public Vec2 Screen(double r, double u, double f)
	{
		return new Vec2((float)((0.5 + 0.5 * (r / f / TanH)) * W), (float)((0.5 - 0.5 * (u / f / TanV)) * H));
	}

	public Vec2? ToScreen(Vec3 cells)
	{
		var (r, u, num) = ToCamera(cells);
		if (!(num <= 0.05))
		{
			return Screen(r, u, num);
		}
		return null;
	}
}
