using Godot;
using System;

namespace ProjectActuate;

internal static class KeyboardDrive
{
    internal static (float Left, float Right) Read(bool editingParameter)
    {
        if (editingParameter)
        {
            return (0f, 0f);
        }

        float throttle = Input.GetAxis("drive_reverse", "drive_forward");
        float steerLeft = Input.GetAxis("turn_right", "turn_left");
        float left = throttle - steerLeft;
        float right = throttle + steerLeft;
        float scale = Math.Max(1f, Math.Max(Math.Abs(left), Math.Abs(right)));
        return (left / scale, right / scale);
    }
}
