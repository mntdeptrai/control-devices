namespace MirrorDevices;

internal static class SelfTest
{
    public static int Run()
    {
        var parsed = AdbClient.ParseDevicesOutput(
            "List of devices attached\n21cf385                device product:r109 model:UTouch device:r109 transport_id:1\n");
        Assert(parsed.Count == 1 && parsed[0].Serial == "21cf385" && parsed[0].State == "device" && parsed[0].Model == "UTouch", "ParseDevicesOutput");

        var size = AdbClient.ParseScreenSize("Physical size: 720x1440\nOverride size: 540x1080");
        Assert(size == new ScreenSize(540, 1080), "ParseScreenSize");

        var escaped = AdbClient.EscapeForAndroidInputText("a b&c\"d");
        Assert(escaped == "a%sb\\&c\\\"d", "EscapeForAndroidInputText");

        var uiNodes = ControlApiServer.ParseUiNodes("<hierarchy><node text=\"\" content-desc=\"Nhập kho\" clickable=\"true\" bounds=\"[36,312][344,605]\" /></hierarchy>");
        Assert(uiNodes.Count == 1 && uiNodes[0].Uid == 1 && uiNodes[0].Label == "Nhập kho" && uiNodes[0].X == 190 && uiNodes[0].Y == 458, "ParseUiNodes");

        Console.Error.WriteLine("SELF_TEST_PASSED");
        return 0;
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"SelfTest failed: {name}");
        }
    }
}
