namespace Aardvark.UI.Tests

open System
open Aardvark.Base
open Aardvark.Application
open Aardvark.Rendering
open Aardvark.UI.Primitives
open Expecto

module ``Orbit Render Tests`` =

    let private withFrozenClock action =
        lock OrbitController.sw (fun () ->
            let running = OrbitController.sw.IsRunning
            OrbitController.sw.Stop()
            try action OrbitController.sw.MicroTime
            finally if running then OrbitController.sw.Start())

    let private bases = [
        V3d.YAxis, V3d.ZAxis
        V3d.XAxis, V3d.YAxis
        V3d(1.0, -1.0, 0.0) / sqrt 2.0, V3d(1.0, 1.0, 2.0) / sqrt 6.0
        2.0 * V3d.XAxis, 3.0 * V3d.YAxis
    ]
    let private active mask bit = mask &&& bit <> 0
    let private prepare basis mask tiny last speed =
        let right, sky = basis
        let m = OrbitState.create' right sky (V3d(2.0, -3.0, 4.0)) 0.7 0.2 5.0
        let d = if tiny then 1e-5 else 1.0
        { m with pan = V2d(0.25, -0.5)
                 targetPan = V2d(0.25, -0.5) + (if active mask 1 then V2d(0.4 * d, -0.3 * d) else V2d.Zero)
                 targetPhi = m.phi + (if active mask 2 then -0.4 * d else 0.0)
                 targetTheta = m.theta + (if active mask 4 then 0.3 * d else 0.0)
                 targetRadius = m._radius + (if active mask 8 then 2.0 * d else 0.0)
                 targetCenter = m.center + (if active mask 16 then V3d(d, -2.0 * d, 3.0 * d) else V3d.Zero)
                 lastRender = last; speed = speed; dragStart = Some(V2i(17, 31)); panning = true
                 moveSensitivity = 2.5; zoomSensitivity = -0.4
                 radiusRange = Range1d(0.3, 80.0); thetaRange = Range1d(-1.1, 1.1)
                 config = { isPan = fun button -> button = MouseButtons.Right } }

    let private cross (a: V3d) (b: V3d) =
        V3d(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X)
    let private norm (a: V3d) = a / Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z)
    let private near (actual: V3d) (expected: V3d) label =
        Expect.isLessThanOrEqual (actual - expected).Length 1e-10 label

    let private check (before: OrbitState) (actual: OrbitState) =
        let dt = before.lastRender |> Option.map (fun last -> (actual.lastRender.Value - last).TotalSeconds) |> Option.defaultValue 0.0
        let part = if dt > 0.0 then Math.Max(0.0, Math.Min(1.0, before.speed * dt / 0.05)) else 0.0
        let scalar start target =
            let delta = target - start
            if abs delta < 1e-4 then target else start + part * delta
        let dp = before.targetPan - before.pan
        let pan = if Math.Sqrt(dp.X * dp.X + dp.Y * dp.Y) < 1e-4 then before.targetPan else before.pan + part * dp
        let dc = before.targetCenter - before.center
        let center =
            if abs dc.X <= 1e-4 && abs dc.Y <= 1e-4 && abs dc.Z <= 1e-4 then before.targetCenter
            else before.center + part * dc
        let phi, theta, radius = scalar before.phi before.targetPhi, scalar before.theta before.targetTheta, scalar before._radius before.targetRadius
        Expect.equal (actual.pan, actual.phi, actual.theta, actual._radius, actual.center) (pan, phi, theta, radius, center) "Independent coordinate interpolation and snapping"
        Expect.equal (actual.sky, actual.right, actual.targetPan, actual.targetPhi, actual.targetTheta, actual.targetRadius, actual.targetCenter)
            (before.sky, before.right, before.targetPan, before.targetPhi, before.targetTheta, before.targetRadius, before.targetCenter) "Raw basis and targets survive"
        Expect.equal (actual.dragStart, actual.panning, actual.radiusRange, actual.thetaRange, actual.moveSensitivity, actual.zoomSensitivity, actual.speed)
            (before.dragStart, before.panning, before.radiusRange, before.thetaRange, before.moveSensitivity, before.zoomSensitivity, before.speed) "Interaction state and configuration values survive"
        Expect.isTrue (obj.ReferenceEquals(actual.config, before.config)) "Configuration identity survives"
        if dp = V2d.Zero && dc = V3d.Zero && before.phi = before.targetPhi && before.theta = before.targetTheta && before._radius = before.targetRadius then
            Expect.isTrue (obj.ReferenceEquals(actual._view, before._view)) "No delta retains the exact camera, without reconstruction"
        else
            Expect.isFalse (obj.ReferenceEquals(actual._view, before._view)) "A pending component reconstructs even if progress is zero"
            // Scalar spherical coordinates in the supplied basis, not OrbitState.withView.
            let position = center + before.right * (radius * Math.Cos phi * Math.Cos theta) +
                           cross before.sky before.right * (radius * Math.Sin phi * Math.Cos theta) + before.sky * (radius * Math.Sin theta)
            let forward = norm (center - position)
            let right = norm (cross forward before.sky)
            let up = norm (cross right forward)
            near actual._view.Location (position + pan.X * right + pan.Y * up) "Independent final panned camera location"
            near actual._view.Forward forward "Independent final forward"
            near actual._view.Right right "Independent final right"
            near actual._view.Up up "Independent final up"
            Expect.equal actual._view.Sky before.sky "View retains raw Sky"
        part

    // Keep measurement outside Expecto computation expressions; setup and assertions are excluded.
    let private allocated (model: OrbitState) =
        for _ in 1 .. 256 do GC.KeepAlive(OrbitController.update model Rendered)
        let mutable minimum = Int64.MaxValue
        let mutable checksum = 0.0
        for _ in 1 .. 3 do
            let before = GC.GetAllocatedBytesForCurrentThread()
            for _ in 1 .. 128 do
                let result = OrbitController.update model Rendered
                checksum <- checksum + result._view.Location.X
            minimum <- min minimum (GC.GetAllocatedBytesForCurrentThread() - before)
        float minimum / 128.0, checksum

    [<Tests>]
    let tests =
        testList "Primitives.Camera.Controller.Orbit.Rendered" [
            test "All component subsets preserve interpolation camera geometry and state" {
                withFrozenClock (fun now ->
                    for basis in bases do
                        for tiny in [false; true] do
                            for name, last, speed in [
                                "initial", None, 1.0
                                "full", Some(now - MicroTime.FromSeconds 1.0), 1.0
                                "fraction", Some(now - MicroTime.FromSeconds 0.025), 0.8
                                "fraction", Some(now - MicroTime.FromSeconds 0.04), 0.4
                                "zero speed", Some(now - MicroTime.FromSeconds 1.0), 0.0
                                "zero elapsed", Some now, 1.0
                                "negative elapsed", Some(now + MicroTime.FromSeconds 1.0), 1.0
                                "negative speed", Some(now - MicroTime.FromSeconds 1.0), -1.0
                            ] do
                                for mask in 0 .. 31 do
                                    let before = prepare basis mask tiny last speed
                                    let actual = OrbitController.update before Rendered
                                    Expect.equal actual.lastRender (Some now) "Exactly the sampled clock is recorded"
                                    let part = check before actual
                                    if name = "fraction" then
                                        Expect.isGreaterThan part 0.0 "Fractional case advances"
                                        Expect.isLessThan part 1.0 "Fractional case does not complete"
                                    elif name = "full" then Expect.equal part 1.0 "Full case completes"
                                    else Expect.equal part 0.0 "Initial or disabled progress remains zero")
            }

            test "Scalar and pan tiny predicates differ from componentwise center snapping" {
                withFrozenClock (fun now ->
                    for value in [-1.001e-4; -1e-4; -0.999e-4; 0.0; 0.999e-4; 1e-4; 1.001e-4] do
                        for elapsed in [0.0; 0.025; 1.0] do
                            let m = prepare bases.Head 0 false (Some(now - MicroTime.FromSeconds elapsed)) 1.0
                            let m = { m with phi = 0.0; theta = 0.0; pan = V2d.Zero; center = V3d.Zero
                                             targetPhi = value; targetTheta = -value; targetRadius = m._radius + value
                                             targetPan = V2d(value, value); targetCenter = V3d(value, -value, value) }
                            let actual = OrbitController.update m Rendered
                            check m actual |> ignore
                            if abs value = 1e-4 && elapsed = 0.0 then
                                Expect.equal actual.phi 0.0 "Scalar equality with epsilon is not tiny"
                                Expect.equal actual.pan V2d.Zero "Pan uses Euclidean length, not componentwise tolerance"
                                Expect.equal actual.center m.targetCenter "Center includes the epsilon boundary per component")
            }

            test "Inactive NaN target deltas retain their coordinates and reconstruction eligibility" {
                withFrozenClock (fun now ->
                    let m = prepare bases.Head 0 false (Some(now - MicroTime.Second)) 1.0
                    let m = { m with targetPan = V2d(Double.NaN); targetPhi = Double.NaN; targetTheta = Double.NaN
                                     targetRadius = Double.NaN; targetCenter = V3d(Double.NaN) }
                    let idle = OrbitController.update m Rendered
                    Expect.isTrue (obj.ReferenceEquals(idle._view, m._view)) "NaN deltas do not satisfy the existing positive-delta predicates"
                    let actual = OrbitController.update { m with targetRadius = m._radius + 1.0 } Rendered
                    Expect.equal (actual.pan, actual.phi, actual.theta, actual.center) (m.pan, m.phi, m.theta, m.center) "Inactive components are not interpolated just because another component changes"
                    Expect.equal actual._radius (m._radius + 1.0) "The independent radius update still completes"
                    Expect.isTrue actual._view.Location.IsFinite "Ignored NaN targets do not enter the final geometry"
                    Expect.equal actual.lastRender (Some now) "Time bookkeeping remains active")
            }

            test "Multiple pending components stay within one camera reconstruction budget" {
                withFrozenClock (fun now ->
                    let measurements = [
                        for tiny in [false; true] do
                            for last in [None; Some(now - MicroTime.FromSeconds 0.025)] do
                                for mask in 1 .. 31 do
                                    if mask &&& (mask - 1) <> 0 then
                                        let single = prepare bases.Head (mask &&& -mask) tiny last 1.0 |> allocated
                                        let multiple = prepare bases.Head mask tiny last 1.0 |> allocated
                                        yield mask, tiny, last, single, multiple
                    ]
                    for mask, tiny, last, (single, a), (multiple, b) in measurements do
                        Expect.isTrue (Double.IsFinite a && Double.IsFinite b) "Consume every completed update"
                        Expect.isLessThanOrEqual multiple (single + 512.0) $"mask={mask}, tiny={tiny}, last={last}: no per-component camera reconstruction")
            }
        ]

    // Original two-camera formula is a bit-level compatibility oracle, not the geometry oracle.
    let private originalView (s : OrbitState) =
        let basis = M44d.FromBasis(s.right, Vec.cross s.sky s.right, s.sky, V3d.Zero)
        let sphere = V2d(s.phi, s.theta).CartesianFromSpherical() * s._radius
        let position = basis.TransformPos sphere + s.center
        let view = CameraView.lookAt position s.center s.sky
        view.WithLocation(view.Location + s.pan.X * view.Right + s.pan.Y * view.Up)

    let private sameFloat expected actual =
        if Double.IsNaN expected then Expect.isTrue (Double.IsNaN actual) "Preserve NaN propagation"
        else Expect.equal (BitConverter.DoubleToInt64Bits actual) (BitConverter.DoubleToInt64Bits expected) "Preserve finite/infinite values and signed zero bits"

    let private sameVector (expected : V3d) (actual : V3d) =
        sameFloat expected.X actual.X; sameFloat expected.Y actual.Y; sameFloat expected.Z actual.Z

    let private sameMatrix (expected : M44d) (actual : M44d) =
        for row in 0 .. 3 do
            for column in 0 .. 3 do sameFloat expected.[row, column] actual.[row, column]

    let private sameView (expected : CameraView) (actual : CameraView) =
        for property in [CameraView.location; CameraView.forward; CameraView.up; CameraView.right; (fun view -> view.Sky)] do
            sameVector (property expected) (property actual)
        sameMatrix expected.ViewTrafo.Forward actual.ViewTrafo.Forward
        sameMatrix expected.ViewTrafo.Backward actual.ViewTrafo.Backward
        let orientation (view : CameraView) =
            try Choice1Of2 (M44d.Rotation view.Orientation)
            with error -> Choice2Of2 (error.GetType(), error.Message)
        match orientation expected, orientation actual with
        | Choice1Of2 e, Choice1Of2 a -> sameMatrix e a
        | Choice2Of2 e, Choice2Of2 a -> Expect.equal a e "Preserve degenerate orientation failure"
        | _ -> failtest "Orientation success/failure changed"

    let private preserved (before : OrbitState) (actual : OrbitState) =
        for expected, result in [before.sky, actual.sky; before.right, actual.right; before.center, actual.center] do sameVector expected result
        for expected, result in [before.phi, actual.phi; before.theta, actual.theta; before._radius, actual._radius; before.pan.X, actual.pan.X; before.pan.Y, actual.pan.Y] do sameFloat expected result
        Expect.equal (actual.targetPhi, actual.targetTheta, actual.targetRadius, actual.targetCenter, actual.targetPan)
            (before.targetPhi, before.targetTheta, before.targetRadius, before.targetCenter, before.targetPan) "Targets survive unchanged"
        Expect.equal (actual.dragStart, actual.panning, actual.lastRender, actual.radiusRange, actual.thetaRange, actual.moveSensitivity, actual.zoomSensitivity, actual.speed)
            (before.dragStart, before.panning, before.lastRender, before.radiusRange, before.thetaRange, before.moveSensitivity, before.zoomSensitivity, before.speed) "Interaction state ranges timing and sensitivities survive"
        Expect.isTrue (obj.ReferenceEquals(actual.config, before.config)) "Configuration identity survives"
        Expect.isFalse (obj.ReferenceEquals(actual._view, before._view)) "Always construct a fresh camera"

    let private perCall (action : unit -> obj) =
        for _ in 1 .. 256 do GC.KeepAlive(action())
        let mutable last = null
        let before = GC.GetAllocatedBytesForCurrentThread()
        for _ in 1 .. 128 do last <- action()
        let bytes = GC.GetAllocatedBytesForCurrentThread() - before
        GC.KeepAlive last
        float bytes / 128.0

    [<Tests>]
    let withViewTests =
        testList "Primitives.Camera.Controller.Orbit.WithView" [
            test "Panned frames transforms and orientation match independent geometry" {
                for basis in bases do
                    let seed = prepare basis 31 false (Some MicroTime.Second) 0.4
                    for center in [V3d.Zero; V3d(2.0, -3.0, 4.0); V3d(1e5, -2e5, 3e5)] do
                        for phi, theta in [0.0, 0.0; Constant.PiHalf, 0.0; -0.7, 0.2; 1.4, -0.5; 2.9, 1.3; -12.0, -1.2] do
                            for radius in [0.1; 5.0; 40.0] do
                                for pan in [V2d.Zero; V2d(0.25, -0.5); V2d(-2.0, 3.0)] do
                                    let before = { seed with center = center; phi = phi; theta = theta; _radius = radius; pan = pan }
                                    let actual = OrbitState.withView before
                                    preserved before actual
                                    sameView (originalView before) actual._view
                                    // Independent association loses a few ulps before center subtraction; the exact oracle above remains bitwise.
                                    let near (a : V3d) (b : V3d) label =
                                        let tolerance = 1e-10 + 32.0 * 2.2204460492503131e-16 * center.Length / radius
                                        Expect.isLessThanOrEqual (a - b).Length tolerance label
                                    let right, sky = basis
                                    let position = center + right * (radius * cos phi * cos theta) + cross sky right * (radius * sin phi * cos theta) + sky * (radius * sin theta)
                                    let forward = norm (center - position)
                                    let cameraRight = norm (cross forward sky)
                                    let up = norm (cross cameraRight forward)
                                    let location = position + pan.X * cameraRight + pan.Y * up
                                    near actual._view.Location location "Independent spherical basis and panned location"
                                    near actual._view.Forward forward "Independent normalized look direction"
                                    near actual._view.Right cameraRight "Independent horizontal frame"
                                    near actual._view.Up up "Independent normalized up"
                                    near (actual._view.ViewTrafo.Forward.TransformPos location) V3d.Zero "View transform maps camera origin to zero"
                                    near (actual._view.ViewTrafo.Forward.TransformDir cameraRight) V3d.XAxis "View transform right axis"
                                    near (actual._view.ViewTrafo.Forward.TransformDir up) V3d.YAxis "View transform up axis"
                                    near (actual._view.ViewTrafo.Forward.TransformDir forward) -V3d.ZAxis "View transform forward axis"
                                    near (actual._view.ViewTrafo.Backward.TransformPos V3d.Zero) location "Inverse view transform camera location"
                                    let rotation = M33d.Rotation actual._view.Orientation
                                    near rotation.C0 cameraRight "Orientation right column"
                                    near rotation.C1 forward "Orientation forward column"
                                    near rotation.C2 up "Orientation up column"
                                    let repeated = OrbitState.withView actual
                                    preserved actual repeated
                                    sameView actual._view repeated._view
            }
            test "Degenerate extreme and nonfinite inputs retain original arithmetic" {
                let seed = prepare bases.Head 31 false (Some MicroTime.Second) 0.4
                let cases = [
                    yield { seed with _radius = 0.0 }; yield { seed with _radius = -2.0 }
                    yield { seed with sky = V3d.Zero }; yield { seed with right = V3d.Zero }
                    yield { seed with right = seed.sky }; yield { seed with right = V3d(1.0, 2.0, 3.0) }
                    yield { seed with right = V3d(1e-300, 0.0, 0.0); sky = V3d(0.0, 1e-300, 0.0) }
                    yield { seed with right = V3d(1e300, 0.0, 0.0); sky = V3d(0.0, 1e300, 0.0) }
                    yield { seed with center = V3d(float (1L <<< 53)); _radius = 0.1 }
                    yield { seed with center = V3d(1e300); _radius = 1e-300 }
                    yield { seed with center = V3d(-0.0, 0.0, -0.0); phi = -0.0; theta = -0.0; pan = V2d(-0.0, -0.0) }
                    for value in [Double.NaN; Double.PositiveInfinity; Double.NegativeInfinity] do
                        yield { seed with phi = value }; yield { seed with theta = value }; yield { seed with _radius = value }
                        yield { seed with center = V3d(value, 2.0, 3.0) }; yield { seed with sky = V3d(0.0, value, 0.0) }
                        yield { seed with right = V3d(value, 0.0, 0.0) }; yield { seed with pan = V2d(value, -value) }
                ]
                for input in cases do
                    for pan in [input.pan; V2d.Zero] do
                        let before = { input with pan = pan }
                        let actual = OrbitState.withView before
                        preserved before actual
                        sameView (originalView before) actual._view
            }
            test "Target-only updates still rebuild a fresh camera without advancing current coordinates" {
                let before = prepare bases.Head 0 false (Some MicroTime.Second) 0.4
                let cases = [
                    before, SetTargetPhi 1.1, { before with targetPhi = 1.1 }
                    before, SetTargetPhi before.targetPhi, before
                    before, SetTargetTheta before.targetTheta, before
                    before, SetTargetRadius before.targetRadius, before
                    before, SetTargetTheta 4.0, { before with targetTheta = 1.1 }
                    before, SetTargetTheta -4.0, { before with targetTheta = -1.1 }
                    before, SetTargetRadius 100.0, { before with targetRadius = 80.0 }
                    before, SetTargetRadius -1.0, { before with targetRadius = 0.3 }
                    before, SetTargetCenter V3d.III, { before with targetCenter = V3d.III; targetPan = V2d.Zero }
                    before, Wheel (V2d(0.0, 3.0)), { before with targetRadius = before.targetRadius - 3.0 * before.zoomSensitivity }
                    before, MouseMove (V2i(22, 28)), { before with targetPan = V2d(-0.125, -0.075) + before.targetPan; dragStart = Some(V2i(22, 28)) }
                    { before with panning = false }, MouseMove (V2i(22, 28)), { before with panning = false; targetPhi = before.targetPhi - 0.125; targetTheta = before.targetTheta - 0.075; dragStart = Some(V2i(22, 28)) }
                ]
                for input, message, expected in cases do
                    let actual = OrbitController.update input message
                    preserved expected actual
                    sameView (originalView input) actual._view
                let idle = { before with dragStart = None }
                Expect.isTrue (obj.ReferenceEquals(OrbitController.update idle (MouseMove V2i.Zero), idle)) "Unpressed movement remains a no-op"
                for message in [MouseDown(MouseButtons.Right, V2i.Zero); MouseUp(MouseButtons.Right, V2i.Zero)] do
                    Expect.isTrue (obj.ReferenceEquals((OrbitController.update before message)._view, before._view)) "Non-reconstructing mouse paths retain the camera"
            }
            test "View reconstruction allocates one camera plus its state record" {
                let seed = prepare bases.Head 0 false None 1.0
                let record = perCall (fun () -> { seed with _view = seed._view } :> obj)
                let camera = perCall (fun () -> CameraView(seed.sky, V3d.Zero, -V3d.XAxis, V3d.ZAxis, V3d.YAxis) :> obj)
                for pan in [V2d.Zero; V2d(0.25, -0.5)] do
                    let before = { seed with pan = pan }
                    let bytes = perCall (fun () -> OrbitState.withView before :> obj)
                    Expect.isLessThanOrEqual bytes (record + camera + 64.0) $"Single-camera budget: state={record} B, camera={camera} B, withView={bytes} B"
            }
        ]
