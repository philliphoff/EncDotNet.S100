using Avalonia;
using Avalonia.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tools;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>
/// Placing and steering own ship on the map (own-ship UX design P3, Q4):
/// select, drag the hull, drag the vector (Shift snaps), keys, undo and Follow.
/// </summary>
public sealed class OwnShipMapEditorTests
{
    private static double Knots(double metresPerSecond) => Speed.FromMetresPerSecond(metresPerSecond).TotalKnots;

    [Fact]
    public void Click_SelectsFirst_AndNeverMoves()
    {
        using var map = new OwnShipMapHarness();
        var before = map.Hull;

        // A drag that starts on an unselected own ship selects it and stays put.
        map.Drag(map.Hull, new Point(before.X + 80, before.Y + 40));

        Assert.True(map.Editor.IsSelected);
        Assert.Equal(before, map.Hull);
        Assert.False(map.Editor.CanUndo);
    }

    [Fact]
    public void ClickOnTheEmptyMap_Deselects_ButAPanDoesNot()
    {
        using var map = new OwnShipMapHarness();
        map.Click(map.Hull);
        Assert.True(map.Editor.IsSelected);

        map.Drag(new Point(100, 100), new Point(200, 150));
        Assert.True(map.Editor.IsSelected);

        map.Click(new Point(100, 100));
        Assert.False(map.Editor.IsSelected);
    }

    [Fact]
    public void PressBesideOwnShip_IsLeftToTheMap()
    {
        using var map = new OwnShipMapHarness();
        Assert.False(map.Gestures.Pressed(new Point(map.Hull.X + 40, map.Hull.Y)));
        map.Gestures.Released(new Point(map.Hull.X + 40, map.Hull.Y), snap: false);
        Assert.False(map.Editor.IsSelected);
    }

    [Fact]
    public void DragTheHull_MovesIt_KeepingCourseAndSpeed()
    {
        using var map = new OwnShipMapHarness();
        map.Click(map.Hull);
        var from = map.Hull;

        map.Drag(from, new Point(from.X + 100, from.Y - 50));

        var fix = map.Provider.Current!;
        Assert.Equal(OwnShipMapHarness.Latitude + 50 / OwnShipMapHarness.PixelsPerDegree, fix.Latitude, 6);
        Assert.Equal(OwnShipMapHarness.Longitude + 100 / OwnShipMapHarness.PixelsPerDegree, fix.Longitude, 6);
        Assert.Equal(90.0, map.Provider.OrderedCourseDeg, 6);
        Assert.Equal(6.0, Knots(map.Provider.OrderedSpeedMs), 6);
        Assert.Equal(OwnShipHandle.None, map.Editor.Dragging);
        Assert.True(map.Editor.CanUndo);
    }

    [Fact]
    public void VectorHandle_IsAtTheTipOfTheOrderedVector()
    {
        using var map = new OwnShipMapHarness();
        map.Click(map.Hull);

        // 6 kn for 6 minutes: 0.6 NM due east.
        var tip = OwnShipMapHarness.ToGeo(map.Tip)!.Value;
        var origin = new GeoPosition(OwnShipMapHarness.Latitude, OwnShipMapHarness.Longitude);
        Assert.Equal(0.6 * 1852.0, Geodesy.MarineGeodesy.DistanceMetres(Navigation.LegGeometry.GreatCircle, origin, tip), 0);
        Assert.Equal(OwnShipHandle.VectorTip, map.Gestures.HitTest(map.Tip));
    }

    [Fact]
    public void DragTheVectorTip_SetsCourseAndSpeed_WithAFollowLabel()
    {
        using var map = new OwnShipMapHarness();
        map.Click(map.Hull);
        var target = Toward(0.0, 1.0);

        map.Gestures.Pressed(map.Tip);
        map.Gestures.Moved(target, snap: false);

        Assert.Equal(OwnShipHandle.VectorTip, map.Editor.Dragging);
        Assert.Equal(0.0, Math.Min(map.Provider.OrderedCourseDeg, 360 - map.Provider.OrderedCourseDeg), 0);
        Assert.Equal(10.0, Knots(map.Provider.OrderedSpeedMs), 1);
        Assert.Equal("000° · 10.0 kn", map.Editor.DragLabel);
        Assert.NotNull(map.Editor.DragLabelAt);

        map.Gestures.Released(target, snap: false);
        Assert.Null(map.Editor.DragLabel);
        Assert.True(map.Editor.IsSelected);
    }

    [Fact]
    public void DragTheVectorTip_WithShift_SnapsTo5DegreesAndHalfAKnot()
    {
        using var map = new OwnShipMapHarness();
        map.Click(map.Hull);
        var target = Toward(47.3, 0.92);

        map.Gestures.Pressed(map.Tip);
        map.Gestures.Moved(target, snap: true);
        map.Gestures.Released(target, snap: true);

        Assert.Equal(45.0, map.Provider.OrderedCourseDeg, 6);
        Assert.Equal(9.0, Knots(map.Provider.OrderedSpeedMs), 6);
    }

    [Fact]
    public void DragTheVectorTip_FromHold_GetsUnderWay()
    {
        using var map = new OwnShipMapHarness();
        map.Provider.Hold();
        map.Click(map.Hull);

        map.Drag(map.Tip, Toward(180.0, 0.5), snap: true);

        Assert.False(map.Provider.IsHeld);
        Assert.Equal(180.0, map.Provider.OrderedCourseDeg, 6);
        Assert.Equal(5.0, Knots(map.Provider.OrderedSpeedMs), 6);
    }

    [Fact]
    public void Keys_SteerWhileSelected_Only()
    {
        using var map = new OwnShipMapHarness();
        Assert.False(map.Editor.HandleKey(Key.Right, KeyModifiers.None));

        map.Editor.Select();
        Assert.True(map.Editor.HandleKey(Key.Right, KeyModifiers.None));
        Assert.Equal(91.0, map.Provider.OrderedCourseDeg, 6);
        Assert.True(map.Editor.HandleKey(Key.Left, KeyModifiers.Shift));
        Assert.Equal(81.0, map.Provider.OrderedCourseDeg, 6);

        // ↑/↓ step the engine telegraph (SLOW → HALF); Shift trims 0.5 kn.
        Assert.True(map.Editor.HandleKey(Key.Up, KeyModifiers.None));
        Assert.Equal(EngineOrder.Half, map.Provider.EngineOrder);
        Assert.Equal(9.0, Knots(map.Provider.OrderedSpeedMs), 6);
        Assert.True(map.Editor.HandleKey(Key.Down, KeyModifiers.Shift));
        Assert.Equal(8.5, Knots(map.Provider.OrderedSpeedMs), 6);

        Assert.True(map.Editor.HandleKey(Key.Space, KeyModifiers.None));
        Assert.True(map.Provider.IsHeld);
        Assert.True(map.Editor.HandleKey(Key.Space, KeyModifiers.None));
        Assert.False(map.Provider.IsHeld);
        Assert.Equal(8.5, Knots(map.Provider.OrderedSpeedMs), 6);
        Assert.True(map.Editor.HandleKey(Key.Down, KeyModifiers.None));
        Assert.Equal(EngineOrder.Slow, map.Provider.EngineOrder);

        Assert.False(map.Editor.HandleKey(Key.A, KeyModifiers.None));
        Assert.True(map.Editor.HandleKey(Key.Escape, KeyModifiers.None));
        Assert.False(map.Editor.IsSelected);
        Assert.False(map.Editor.HandleKey(Key.Escape, KeyModifiers.None));
    }

    [Fact]
    public void Keys_OutsideTheMap_AreLeftAlone()
    {
        using var map = new OwnShipMapHarness();
        map.Editor.Select();

        Assert.False(OwnShipKeys.Handle(map.Editor, Key.Right, KeyModifiers.None, RouteEditorKeys.KeyScope.TextInput));
        Assert.False(OwnShipKeys.Handle(map.Editor, Key.Right, KeyModifiers.None, RouteEditorKeys.KeyScope.Other));
        Assert.True(OwnShipKeys.Handle(map.Editor, Key.Right, KeyModifiers.None, RouteEditorKeys.KeyScope.Map));
        Assert.Equal(91.0, map.Provider.OrderedCourseDeg, 6);
    }

    [Fact]
    public void Undo_TakesBackMapEdits_InTurn()
    {
        using var map = new OwnShipMapHarness();
        map.Click(map.Hull);
        map.Drag(map.Hull, new Point(map.Hull.X + 100, map.Hull.Y));
        map.Drag(map.Tip, Toward(0.0, 1.0), snap: true);
        Assert.Equal(10.0, Knots(map.Provider.OrderedSpeedMs), 6);

        Assert.True(map.Editor.HandleKey(Key.Z, KeyModifiers.Control));
        Assert.Equal(90.0, map.Provider.OrderedCourseDeg, 6);
        Assert.Equal(6.0, Knots(map.Provider.OrderedSpeedMs), 6);
        Assert.NotEqual(OwnShipMapHarness.Longitude, map.Provider.Current!.Longitude, 6);

        Assert.True(map.Editor.HandleKey(Key.Z, KeyModifiers.Meta));
        Assert.Equal(OwnShipMapHarness.Longitude, map.Provider.Current!.Longitude, 6);
        Assert.Equal(OwnShipMapHarness.Latitude, map.Provider.Current!.Latitude, 6);

        // Nothing left: Ctrl+Z goes on to the route editor.
        Assert.False(map.Editor.CanUndo);
        Assert.False(map.Editor.HandleKey(Key.Z, KeyModifiers.Control));
    }

    [Fact]
    public void Undo_PutsBackAHold()
    {
        using var map = new OwnShipMapHarness();
        map.Provider.Hold();
        map.Editor.Select();

        map.Editor.HandleKey(Key.Up, KeyModifiers.None);
        Assert.False(map.Provider.IsHeld);

        map.Editor.Undo();
        Assert.True(map.Provider.IsHeld);
        Assert.Equal(6.0, Knots(map.Provider.ResumeSpeedMs), 6);
    }

    [Fact]
    public void Follow_CentresAtOnce_ThenWhenOwnShipLeavesTheMiddleThird()
    {
        using var map = new OwnShipMapHarness();

        map.Editor.IsFollowing = true;
        Assert.Single(map.Viewport.Centred);

        // Still in the middle third: the map stays.
        map.Provider.SetState(OwnShipMapHarness.Latitude + 0.005, OwnShipMapHarness.Longitude);
        Assert.Single(map.Viewport.Centred);

        // Into the outer third: the map re-centres on it.
        map.Provider.SetState(OwnShipMapHarness.Latitude + 0.012, OwnShipMapHarness.Longitude);
        Assert.Equal(2, map.Viewport.Centred.Count);
        Assert.Equal(OwnShipMapHarness.Latitude + 0.012, map.Viewport.Centred[^1].Latitude, 9);
    }

    [Fact]
    public void Follow_StopsWhenTheUserPans_OrOwnShipIsTurnedOff()
    {
        using var map = new OwnShipMapHarness();
        map.Editor.IsFollowing = true;

        map.Drag(new Point(100, 100), new Point(300, 300));
        Assert.False(map.Editor.IsFollowing);

        map.Editor.IsFollowing = true;
        map.Editor.Select();
        map.Editor.NotifyShownChanged(false);
        Assert.False(map.Editor.IsFollowing);
        Assert.False(map.Editor.IsSelected);
    }

    [Theory]
    [InlineData(50.8, -1.3, true)]
    [InlineData(50.79, -1.3, false)]
    [InlineData(50.8, -1.315, false)]
    [InlineData(50.806, -1.295, true)]
    public void MiddleThird(double latitude, double longitude, bool inside)
    {
        var view = new MapViewportSnapshot
        {
            MinLatitude = 50.78,
            MaxLatitude = 50.82,
            MinLongitude = -1.33,
            MaxLongitude = -1.27,
        };
        Assert.Equal(inside, OwnShipMapEditor.InMiddleThird(view, latitude, longitude));
    }

    [Fact]
    public void OwnShipOff_HasNoHandles()
    {
        using var map = new OwnShipMapHarness(shown: false);
        Assert.False(map.Gestures.Pressed(OwnShipMapHarness.Centre));
        Assert.False(map.Editor.IsSelected);
        Assert.Null(map.Editor.Position);
    }

    /// <summary>The point on the test map at <paramref name="bearing"/> and <paramref name="nauticalMiles"/> from own ship.</summary>
    private static Point Toward(double bearing, double nauticalMiles)
    {
        var to = Geodesy.MarineGeodesy.Destination(
            Navigation.LegGeometry.GreatCircle,
            new GeoPosition(OwnShipMapHarness.Latitude, OwnShipMapHarness.Longitude),
            bearing,
            nauticalMiles * 1852.0);
        return OwnShipMapHarness.ToScreen(to)!.Value;
    }

    private static OwnShipTrack EastboundTrack() => new(
        "route-1",
        "Approach",
        [new OwnShipTrackLeg(
            new GeoPosition(OwnShipMapHarness.Latitude, OwnShipMapHarness.Longitude - 0.05),
            new GeoPosition(OwnShipMapHarness.Latitude, OwnShipMapHarness.Longitude + 0.1),
            IsGreatCircle: false,
            463.0,
            463.0,
            9.0)],
        ["WP 1", "WP 2"]);

    [Fact]
    public void InTrack_TheSteeringKeysAndVectorHandleAreLocked_AndMovingTheHullKeepsTrack()
    {
        using var map = new OwnShipMapHarness();
        map.Provider.FollowTrack(EastboundTrack(), OwnShipTrackJoin.NearestPoint);
        map.Editor.Select();
        var course = map.Provider.OrderedCourseDeg;

        Assert.True(map.Editor.HandleKey(Key.Right, KeyModifiers.Shift));
        Assert.True(map.Editor.HandleKey(Key.Up, KeyModifiers.None));
        Assert.True(map.Editor.HandleKey(Key.Space, KeyModifiers.None));

        Assert.Equal(OwnShipSteerBy.Track, map.Provider.SteerBy);
        Assert.Equal(course, map.Provider.OrderedCourseDeg, 6);
        Assert.Equal(EngineOrder.Half, map.Provider.EngineOrder);
        Assert.Null(map.Editor.VectorTip(map.Gestures.MetresPerPixel));

        var before = map.Hull;
        map.Drag(before, new Point(before.X, before.Y + 20));

        Assert.Equal(OwnShipSteerBy.Track, map.Provider.SteerBy);
        Assert.NotEqual(before, map.Hull);
    }

    private static FakeVesselLink Shadow(OwnShipMapHarness map, bool lost)
    {
        var link = new FakeVesselLink
        {
            Status = new HelmVesselStatus(
                235001234, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, lost ? TimeSpan.FromMinutes(3) : null),
        };
        map.Editor.VesselLink = link;
        return link;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhileShadowing_TheHullDragVectorHandleAndSteeringKeysAreLocked(bool lost)
    {
        using var map = new OwnShipMapHarness();
        map.Click(map.Hull);
        map.Drag(map.Hull, new Point(map.Hull.X + 20, map.Hull.Y)); // an edit before shadowing, to undo
        Assert.True(map.Editor.CanUndo);
        Shadow(map, lost);
        var before = map.Provider.Current!;
        var course = map.Provider.OrderedCourseDeg;
        var order = map.Provider.EngineOrder;

        Assert.True(map.Editor.IsShadowing);
        Assert.True(map.Editor.IsSelected);
        Assert.Null(map.Editor.VectorTip(map.Gestures.MetresPerPixel));

        // The hull is still own ship (selection, context menu) but doesn't drag,
        // and the press doesn't pan the map either.
        Assert.Equal(OwnShipHandle.Hull, map.Gestures.HitTest(map.Hull));
        var from = map.Hull;
        map.Gestures.Pressed(from);
        Assert.True(map.Gestures.Moved(new Point(from.X + 60, from.Y + 30), snap: false));
        Assert.False(map.Gestures.IsPanning);
        map.Gestures.Released(new Point(from.X + 60, from.Y + 30), snap: false);
        Assert.False(map.Editor.BeginDrag(OwnShipHandle.VectorTip, new GeoPosition(OwnShipMapHarness.Latitude, OwnShipMapHarness.Longitude)));

        // The steering keys are taken and do nothing; undo isn't offered.
        Assert.True(map.Editor.HandleKey(Key.Left, KeyModifiers.None));
        Assert.True(map.Editor.HandleKey(Key.Right, KeyModifiers.Shift));
        Assert.True(map.Editor.HandleKey(Key.Up, KeyModifiers.None));
        Assert.True(map.Editor.HandleKey(Key.Down, KeyModifiers.Shift));
        Assert.True(map.Editor.HandleKey(Key.Space, KeyModifiers.None));
        Assert.False(map.Editor.CanUndo);
        Assert.False(map.Editor.HandleKey(Key.Z, KeyModifiers.Control));

        // Nor do the context menu's commands, should one be reached.
        map.Editor.PutHere(new GeoPosition(OwnShipMapHarness.Latitude + 0.01, OwnShipMapHarness.Longitude));
        map.Editor.SteerToward(new GeoPosition(OwnShipMapHarness.Latitude + 0.01, OwnShipMapHarness.Longitude));
        map.Editor.ToggleHold();

        var after = map.Provider.Current!;
        Assert.Equal(before.Latitude, after.Latitude, 9);
        Assert.Equal(before.Longitude, after.Longitude, 9);
        Assert.Equal(course, map.Provider.OrderedCourseDeg, 6);
        Assert.Equal(order, map.Provider.EngineOrder);
        Assert.False(map.Provider.IsHeld);
        Assert.Equal(OwnShipHandle.None, map.Editor.Dragging);

        // Esc still deselects.
        Assert.True(map.Editor.HandleKey(Key.Escape, KeyModifiers.None));
        Assert.False(map.Editor.IsSelected);
    }

    [Fact]
    public void StartingToShadow_EndsADragInProgress_AndReleasingUnlocks()
    {
        using var map = new OwnShipMapHarness();
        map.Click(map.Hull);
        var changes = 0;
        map.Editor.Changed += (_, _) => changes++;
        map.Gestures.Pressed(map.Tip);
        map.Gestures.Moved(new Point(map.Tip.X + 30, map.Tip.Y), snap: false);
        Assert.Equal(OwnShipHandle.VectorTip, map.Editor.Dragging);

        changes = 0;
        var link = Shadow(map, lost: false);
        Assert.Equal(OwnShipHandle.None, map.Editor.Dragging);
        Assert.Null(map.Editor.DragLabel);
        Assert.True(changes > 0); // the overlay redraws without the handle

        link.Release();
        Assert.False(map.Editor.IsShadowing);
        Assert.NotNull(map.Editor.VectorTip(map.Gestures.MetresPerPixel));
        var course = map.Provider.OrderedCourseDeg;
        Assert.True(map.Editor.HandleKey(Key.Right, KeyModifiers.None));
        Assert.Equal(course + OwnShipMapEditor.CourseStepDeg, map.Provider.OrderedCourseDeg, 6);
    }

    [Fact]
    public void AfterStartingFromAVessel_OwnShipSteersAsUsual()
    {
        using var map = new OwnShipMapHarness();
        map.Editor.VesselLink = new FakeVesselLink
        {
            Status = new HelmVesselStatus(235001234, "NORTHERN PETREL", HelmVesselMode.StartFrom, DateTimeOffset.UnixEpoch, null),
        };
        map.Click(map.Hull);

        Assert.False(map.Editor.IsShadowing);
        Assert.NotNull(map.Editor.VectorTip(map.Gestures.MetresPerPixel));
        var from = map.Hull;
        map.Drag(from, new Point(from.X + 40, from.Y));
        Assert.NotEqual(from, map.Hull);
    }
}
