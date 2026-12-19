using System.Numerics;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// Math used by the on-screen bone gizmo. Only uses System.Numerics so it can be tested without the game.
/// All matrices are row-vector (System.Numerics layout).
/// </summary>
internal static class GizmoMath
{
    private const float DegToRad = MathF.PI / 180f;
    private const float RadToDeg = 180f / MathF.PI;

    public static Matrix4x4 World(Vector3 position, Quaternion rotation, Vector3 scale)
        => Matrix4x4.CreateScale(scale)
            * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(rotation))
            * Matrix4x4.CreateTranslation(position);

    public static Matrix4x4 BoneMatrix(Vector3 position, Quaternion rotation)
        => Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);

    /// <summary>
    /// The game uses a reversed-Z projection with an infinite far plane, ImGuizmo needs conventional depth terms.
    /// Orthographic projections (M44 != 0) are returned unchanged.
    /// </summary>
    public static Matrix4x4 GizmoProjection(Matrix4x4 gameProjection, float near, float far)
    {
        if (gameProjection.M44 != 0)
            return gameProjection;

        if (!float.IsFinite(far) || far <= near)
            far = near * 100000f;

        var projection = gameProjection;
        projection.M33 = -(far + near) / (far - near);
        projection.M43 = -(2 * far * near) / (far - near);
        return projection;
    }

    public static bool Project(Vector3 point, in Matrix4x4 toClip, Vector2 origin, Vector2 size, out Vector2 screen)
    {
        var clip = Vector4.Transform(point, toClip);
        if (clip.W < 1e-4f)
        {
            screen = default;
            return false;
        }

        screen = origin + new Vector2(
            (clip.X / clip.W + 1) * 0.5f * size.X,
            (1 - clip.Y / clip.W) * 0.5f * size.Y);
        return true;
    }

    /// <summary> Same convention as the template's rotation values: X is yaw, Y is pitch, Z is roll, in degrees. </summary>
    public static Quaternion FromEulerDegrees(Vector3 degrees)
        => Quaternion.CreateFromYawPitchRoll(degrees.X * DegToRad, degrees.Y * DegToRad, degrees.Z * DegToRad);

    /// <summary> Exact inverse of <see cref="FromEulerDegrees"/>. </summary>
    public static Vector3 ToEulerDegrees(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        var (x, y, z, w) = (q.X, q.Y, q.Z, q.W);

        var sinPitch = 2 * (w * x - y * z);
        var pitch = MathF.Asin(Math.Clamp(sinPitch, -1f, 1f));

        float yaw, roll;
        if (MathF.Abs(sinPitch) < 0.99999f)
        {
            yaw = MathF.Atan2(2 * (x * z + w * y), 1 - 2 * (x * x + y * y));
            roll = MathF.Atan2(2 * (x * y + w * z), 1 - 2 * (x * x + z * z));
        }
        else
        {
            //gimbal lock: only yaw +- roll is defined, put all of it into yaw
            roll = 0;
            yaw = MathF.Atan2(2 * (w * y - x * z), 1 - 2 * (y * y + z * z));
        }

        return new Vector3(yaw, pitch, roll) * RadToDeg;
    }

    /// <summary> Splits a matrix into position, rotation (from the normalised basis rows) and the length of each basis row. </summary>
    public static (Vector3 Position, Quaternion Rotation, Vector3 RowLengths) Decompose(in Matrix4x4 matrix)
    {
        var row1 = new Vector3(matrix.M11, matrix.M12, matrix.M13);
        var row2 = new Vector3(matrix.M21, matrix.M22, matrix.M23);
        var row3 = new Vector3(matrix.M31, matrix.M32, matrix.M33);
        var lengths = new Vector3(row1.Length(), row2.Length(), row3.Length());

        row1 /= lengths.X;
        row2 /= lengths.Y;
        row3 /= lengths.Z;

        var basis = new Matrix4x4(
            row1.X, row1.Y, row1.Z, 0,
            row2.X, row2.Y, row2.Z, 0,
            row3.X, row3.Y, row3.Z, 0,
            0, 0, 0, 1);

        return (matrix.Translation, Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(basis)), lengths);
    }

    /// <summary> New translation edit after moving the gizmo from <paramref name="start"/> to <paramref name="now"/>. </summary>
    /// <param name="startTranslation"> The edit's translation at drag start, returned unchanged when the gizmo has not really moved. </param>
    /// <param name="startModelRotation"> The bone's model rotation at drag start, edit included. </param>
    public static Vector3 MovedTranslation(Vector3 startTranslation, Quaternion startModelRotation, in Matrix4x4 start, in Matrix4x4 now)
    {
        var delta = now.Translation - start.Translation;
        if (delta.LengthSquared() < 1e-12f)
            return startTranslation;

        return startTranslation + Vector3.Transform(delta, Quaternion.Inverse(startModelRotation));
    }

    /// <summary> New rotation edit (euler degrees) after turning the gizmo from <paramref name="start"/> to <paramref name="now"/>. </summary>
    /// <param name="startRotation"> The edit's rotation at drag start, euler degrees, returned unchanged when the gizmo has not really turned. </param>
    /// <param name="startModelRotation"> The bone's model rotation at drag start, edit included. </param>
    public static Vector3 RotatedRotation(Vector3 startRotation, Quaternion startModelRotation, in Matrix4x4 start, in Matrix4x4 now)
    {
        var current = Decompose(now).Rotation;

        //the vector part of the turn since drag start is precise for small angles, unlike 1 - |dot|
        var turn = Quaternion.Multiply(Quaternion.Inverse(Decompose(start).Rotation), current);
        if (turn.X * turn.X + turn.Y * turn.Y + turn.Z * turn.Z < 1e-10f)
            return startRotation;

        var q = Quaternion.Multiply(
            Quaternion.Multiply(FromEulerDegrees(startRotation), Quaternion.Inverse(startModelRotation)),
            current);
        return ToEulerDegrees(Quaternion.Normalize(q));
    }

    /// <summary> New scale edit after scaling the gizmo from <paramref name="start"/> to <paramref name="now"/>. </summary>
    /// <param name="startScaling"> The edit's scale at drag start, each component kept unchanged when its axis has not really scaled. </param>
    public static Vector3 ScaledScaling(Vector3 startScaling, in Matrix4x4 start, in Matrix4x4 now)
    {
        var ratio = Decompose(now).RowLengths / Decompose(start).RowLengths;
        return new Vector3(Scale(startScaling.X, ratio.X), Scale(startScaling.Y, ratio.Y), Scale(startScaling.Z, ratio.Z));

        static float Scale(float value, float ratio)
            => MathF.Abs(ratio - 1) < 1e-6f ? value : value * ratio;
    }
}
