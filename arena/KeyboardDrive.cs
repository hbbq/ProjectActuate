using Godot;
using System;

namespace ProjectActuate;

internal sealed class KeyboardDrive(IMotorHardware motors)
{
    public void Update(bool editingParameter)
    {
        if (editingParameter)
        {
            motors.SetMotorPowers(0f, 0f);
            return;
        }

        float throttle = Input.GetAxis("drive_reverse", "drive_forward");
        float steerLeft = Input.GetAxis("turn_right", "turn_left");
        float left = throttle - steerLeft;
        float right = throttle + steerLeft;
        float scale = Math.Max(1f, Math.Max(Math.Abs(left), Math.Abs(right)));
        motors.SetMotorPowers(left / scale, right / scale);
    }
}
