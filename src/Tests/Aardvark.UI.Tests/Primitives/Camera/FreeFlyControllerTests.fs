namespace Aardvark.UI.Tests

open Aardvark.Base
open Aardvark.Application
open Aardvark.Rendering
open Aardvark.UI
open Aardvark.UI.Primitives
open Aardvark.UI.Primitives.TouchStick
open Expecto

module ``FreeFlyController Tests`` =

    let private modifiers shift : KeyModifiers = { shift = shift; alt = false; ctrl = false }
    let private down shift key state = FreeFlyController.update state (FreeFlyController.KeyDown(modifiers shift, key))
    let private up shift key state = FreeFlyController.update state (FreeFlyController.KeyUp(modifiers shift, key))
    let private blur state = FreeFlyController.update state FreeFlyController.Blur
    let private flags (state : CameraControllerState) =
        state.forward, state.backward, state.left, state.right, state.upward, state.downward
    let private stopped = false, false, false, false, false, false
    let private vertical = [Keys.W, V3d(0.0, 1.0, 0.0); Keys.S, V3d(0.0, -1.0, 0.0)]

    let private states =
        let view = CameraView.lookAt (V3d(4.0, -2.0, 7.0)) V3d.Zero V3d.ZAxis
        let populated =
            { FreeFlyController.initial with
                view = view; freeFlyConfig = { FreeFlyConfig.initial with moveSensitivity = 2.5; panConstant = 0.125; touchScalesExponentially = false }
                lastTime = Some 12.5; animating = true; dragStart = V2i(30, 40); movePos = V2i(-9, 11)
                look = true; zoom = true; pan = true; dolly = true; isWheel = true; scrolling = true
                rotateVec = V3d(0.25, -0.5, 0.75); moveSpeed = 2.0; panSpeed = 3.0; upSpeed = 0.6; downSpeed = 0.4
                sensitivity = 1.25; scrollSensitivity = 1.5; zoomFactor = 0.2; panFactor = 0.3; rotationFactor = 0.4
                orbitCenter = Some (V3d(3.0, 2.0, 1.0)); stash = Some FreeFlyController.initial
                targetPhiTheta = V2d(0.1, -0.2); targetPan = V2d(0.3, -0.4); targetDolly = 2.0; targetZoom = 3.0
                targetJump = Some (CameraView.lookAt (V3d(1.0, 3.0, 8.0)) V3d.Zero V3d.YAxis) }
        ["initial", FreeFlyController.initial; "populated", populated]

    let private checkReset context (before : CameraControllerState) (actual : CameraControllerState) =
        Expect.equal actual.moveVec V3d.Zero $"{context}: stop movement"
        Expect.equal (flags actual) stopped $"{context}: clear every directional flag"
        let expected =
            { before with lastTime = None; moveVec = V3d.Zero; dragStart = V2i.Zero
                          look = false; zoom = false; pan = false
                          forward = false; backward = false; left = false; right = false; upward = false; downward = false }
        Expect.equal actual expected $"{context}: only the existing reset and vertical flags change"
        Expect.isTrue (obj.ReferenceEquals(actual.view, before.view)) $"{context}: camera identity"
        Expect.isTrue (obj.ReferenceEquals(actual.freeFlyConfig, before.freeFlyConfig)) $"{context}: configuration identity"

    let private checkFlags context state key =
        let held = down true key state
        checkReset context held (blur held)

    let private checkRelease context state key shift =
        let blurred = state |> down true key |> blur
        let released = up shift key blurred
        Expect.equal released.moveVec V3d.Zero $"{context}: delayed release cannot introduce movement"
        Expect.equal (flags released) stopped $"{context}: released flags remain clear"
        Expect.isTrue (obj.ReferenceEquals(released, blurred)) $"{context}: delayed release is a no-op"
        let repeated = up shift key released
        Expect.isTrue (obj.ReferenceEquals(released, repeated)) $"{context}: repeated release is a no-op"

    let private checkResume context state key direction blurCount =
        let mutable blurred = down true key state
        for _ in 1 .. blurCount do blurred <- blur blurred
        let pressed = down true key blurred
        Expect.equal pressed.moveVec direction $"{context}: a new shifted press moves vertically"
        Expect.equal (pressed.upward, pressed.downward) (key = Keys.W, key = Keys.S) $"{context}: new vertical key state"
        Expect.isTrue (obj.ReferenceEquals(pressed, down true key pressed)) $"{context}: repeated press cannot accumulate movement"
        let released = up false key pressed
        Expect.equal released.moveVec V3d.Zero $"{context}: release stops the new movement"
        Expect.equal (flags released) stopped $"{context}: release clears the new key state"

    let private checkAllHeld context state =
        let held =
            state |> down false Keys.W |> down false Keys.S |> down false Keys.A |> down false Keys.D
                  |> down true Keys.W |> down true Keys.S
        Expect.equal (flags held) (true, true, true, true, true, true) $"{context}: all keys were actually pressed"
        Expect.equal held.moveVec V3d.Zero $"{context}: opposing directions cancel"
        let blurred = blur held
        checkReset context held blurred
        checkReset context blurred (blur blurred)
        let mutable released = blurred
        for key in [Keys.W; Keys.S; Keys.A; Keys.D] do
            released <- up false key released
            Expect.equal released.moveVec V3d.Zero $"{context}: combined-key release cannot restart movement"
            Expect.equal (flags released) stopped $"{context}: combined-key flags remain clear"

    let private checkControls context state =
        let ordinary = [Keys.W, V3d(0.0, 0.0, 1.0); Keys.S, V3d(0.0, 0.0, -1.0); Keys.A, V3d(-1.0, 0.0, 0.0); Keys.D, V3d(1.0, 0.0, 0.0)]
        for key, direction in ordinary do
            let held = down false key state
            Expect.equal held.moveVec direction $"{context}: ordinary {key} direction"
            Expect.equal (held.upward, held.downward) (false, false) $"{context}: ordinary keys are not vertical"
            Expect.isTrue (obj.ReferenceEquals(held, down false key held)) $"{context}: repeated ordinary press is ignored"
            for shift in [false; true] do
                let released = up shift key held
                Expect.equal released.moveVec V3d.Zero $"{context}: ordinary release with either Shift state"
                Expect.equal (flags released) stopped $"{context}: ordinary release clears key state"
                Expect.isTrue (obj.ReferenceEquals(released, up shift key released)) $"{context}: repeated ordinary release is ignored"
                let blurred = blur held
                checkReset context held blurred
                Expect.isTrue (obj.ReferenceEquals(blurred, up shift key blurred)) $"{context}: ordinary release after Blur is ignored"
        for key, direction in vertical do
            let held = down true key state
            Expect.equal held.moveVec direction $"{context}: uninterrupted shifted direction"
            Expect.isTrue (obj.ReferenceEquals(held, down true key held)) $"{context}: uninterrupted repeated press is ignored"
            for shift in [false; true] do
                let released = up shift key held
                Expect.equal released.moveVec V3d.Zero $"{context}: uninterrupted shifted release"
                Expect.equal (flags released) stopped $"{context}: uninterrupted shifted flags"
        let opposed = state |> down true Keys.W |> down true Keys.S
        Expect.equal opposed.moveVec V3d.Zero $"{context}: uninterrupted vertical opposition"
        let descending = up true Keys.W opposed
        Expect.equal descending.moveVec (V3d(0.0, -1.0, 0.0)) $"{context}: releasing upward leaves downward movement"
        Expect.equal (up true Keys.S descending).moveVec V3d.Zero $"{context}: releasing both stops movement"
        checkReset context state (blur state)

    let private horizontal =
        [Keys.W, V3d.OOI; Keys.S, -V3d.OOI; Keys.A, -V3d.IOO; Keys.D, V3d.IOO]

    let private keyboard keys =
        horizontal |> List.sumBy (fun (key, direction) -> if Set.contains key keys then direction else V3d.Zero)

    let private stickVector exponential (stick : TouchStickState) =
        let distance = if exponential then 2.5 * (stick.distance ** 1.75) else 3.125 * stick.distance
        let angle = stick.angle * System.Math.PI / 180.0
        V3d(distance * cos angle, 0.0, -distance * sin angle)

    let private stickUpdates : TouchStickState list =
        [{ distance = 0.25; angle = 0.0 }; { distance = 0.5; angle = 90.0 }
         { distance = 1.0; angle = -135.0 }; { distance = 0.0; angle = 37.0 }]

    let private checkMovement context (expected : V3d) (actual : CameraControllerState) =
        Expect.isLessThan (Vec.Distance(actual.moveVec, expected)) 1E-12 $"{context}: keyboard plus current stick, without accumulation"
        Expect.equal actual.moveVec.Y expected.Y $"{context}: preserve vertical contribution exactly"

    let private withFrozenClock action =
        lock FreeFlyController.sw (fun () ->
            let wasRunning = FreeFlyController.sw.IsRunning
            FreeFlyController.sw.Stop()
            try action FreeFlyController.sw.Elapsed.TotalSeconds
            finally
                if wasRunning then FreeFlyController.sw.Start())

    let private checkStick now context expected message (before : CameraControllerState) =
        let actual = FreeFlyController.update before message
        checkMovement context expected actual
        let expectedState =
            { before with moveVec = actual.moveVec; animating = true
                          lastTime = if before.animating then before.lastTime else Some now }
        Expect.equal { actual with view = before.view } expectedState $"{context}: only movement and existing animation activation change"
        for property in [CameraView.location; CameraView.forward; CameraView.up; CameraView.right; (fun view -> view.Sky)] do
            Expect.equal (property actual.view) (property before.view) $"{context}: preserve camera frame"
        Expect.equal (obj.ReferenceEquals(actual.view, before.view)) before.animating $"{context}: existing animation view invalidation"
        actual

    [<Tests>]
    let tests =
        testList "Primitives.Camera.Controller.FreeFly" [
            test "Blur clears every directional flag without broadening the reset" {
                for name, state in states do
                    for key, _ in vertical do checkFlags $"{name}, {key}" state key
                    checkAllHeld name state
            }
            test "Key releases after Blur cannot restart vertical movement" {
                for name, state in states do
                    for key, _ in vertical do
                        for shift in [false; true] do checkRelease $"{name}, {key}, shift={shift}" state key shift
            }
            test "Shifted movement resumes after single or repeated Blur" {
                for name, state in states do
                    for key, direction in vertical do
                        for count in [1; 2] do checkResume $"{name}, {key}, blurs={count}" state key direction count
            }
            test "Ordinary WASD and uninterrupted repeated key events retain behavior" {
                for name, state in states do checkControls name state
            }
            test "Movement sticks retain every held WASD combination in either input order" {
                withFrozenClock (fun now ->
                    for name, seed in states do
                        for exponential in [false; true] do
                            for mask in 0 .. 15 do
                                let keys =
                                    horizontal |> List.indexed |> List.choose (fun (i, (key, _)) ->
                                        if mask &&& (1 <<< i) <> 0 then Some key else None)
                                for stickFirst in [false; true] do
                                    let context = $"{name}, exponential={exponential}, mask={mask}, stickFirst={stickFirst}"
                                    let mutable state = { seed with freeFlyConfig = { seed.freeFlyConfig with touchScalesExponentially = exponential } }
                                    let first = stickUpdates.Head
                                    let initialStick = if stickFirst then stickVector exponential first else V3d.Zero
                                    if stickFirst then
                                        state <- checkStick now context initialStick (FreeFlyController.MoveMovStick first) state
                                    let mutable held = Set.empty
                                    for key in keys do
                                        held <- Set.add key held
                                        state <- down false key state
                                        checkMovement context (keyboard held + initialStick) state
                                    // Repeated samples replace the stick contribution, including neutral samples.
                                    for stick in stickUpdates @ stickUpdates do
                                        state <- checkStick now context (keyboard held + stickVector exponential stick) (FreeFlyController.MoveMovStick stick) state
                                    for _ in 1 .. 2 do
                                        state <- checkStick now context (keyboard held) FreeFlyController.ReleaseMovStick state
                                    for key in keys do
                                        held <- Set.remove key held
                                        state <- up true key state
                                        checkMovement context (keyboard held) state
                                    Expect.equal (flags state) stopped $"{context}: every key released")
            }
            test "Interleaved key release and repress cannot introduce reverse drift" {
                withFrozenClock (fun now ->
                    for exponential in [false; true] do
                        for key, direction in horizontal do
                            let seed = { FreeFlyController.initial with freeFlyConfig = { FreeFlyConfig.initial with touchScalesExponentially = exponential } }
                            let context = $"{key}, exponential={exponential}"
                            // Includes W-down / stick-release / W-up, with no preceding stick sample.
                            let held = down false key seed
                            let released = checkStick now context direction FreeFlyController.ReleaseMovStick held
                            let stopped = up false key released
                            Expect.equal stopped.moveVec V3d.Zero $"{context}: no reverse drift after key-up"
                            let stick = stickUpdates.[2]
                            let vector = stickVector exponential stick
                            let mutable state = checkStick now context (direction + vector) (FreeFlyController.MoveMovStick stick) held
                            for _ in 1 .. 3 do
                                state <- up false key state
                                checkMovement context vector state
                                Expect.isTrue (obj.ReferenceEquals(state, up true key state)) $"{context}: repeated key release is ignored"
                                state <- checkStick now context vector (FreeFlyController.MoveMovStick stick) state
                                state <- down false key state
                                checkMovement context (direction + vector) state
                                Expect.isTrue (obj.ReferenceEquals(state, down false key state)) $"{context}: repeated key press is ignored"
                                state <- checkStick now context (direction + vector) (FreeFlyController.MoveMovStick stick) state
                            state <- checkStick now context direction FreeFlyController.ReleaseMovStick state
                            state <- up false key state
                            Expect.equal state.moveVec V3d.Zero $"{context}: final key release stops all movement")
            }
            test "Mixed horizontal input preserves shifted and trigger vertical movement" {
                withFrozenClock (fun now ->
                    for name, seed in states do
                        for exponential in [false; true] do
                            for verticalKeys in [[Keys.W]; [Keys.S]; [Keys.W; Keys.S]] do
                                let context = $"{name}, exponential={exponential}, vertical={verticalKeys}"
                                let mutable y = seed.upSpeed - seed.downSpeed
                                let mutable state = { seed with moveVec = V3d(0.0, y, 0.0); freeFlyConfig = { seed.freeFlyConfig with touchScalesExponentially = exponential } }
                                state <- state |> down false Keys.W |> down false Keys.A
                                for key in verticalKeys do
                                    state <- down true key state
                                    y <- y + (if key = Keys.W then 1.0 else -1.0)
                                let mutable oldUp = seed.upSpeed
                                let mutable oldDown = seed.downSpeed
                                for upper, lower in [0.9, 0.2; 0.9, 0.2; 0.1, 0.8; 0.0, 0.0] do
                                    state <- FreeFlyController.update state (FreeFlyController.PanUp upper)
                                    y <- y + (upper - oldUp)
                                    oldUp <- upper
                                    state <- FreeFlyController.update state (FreeFlyController.PanDown lower)
                                    y <- y - (lower - oldDown)
                                    oldDown <- lower
                                    for stick in stickUpdates do
                                        let expected = V3d(-1.0, y, 1.0) + stickVector exponential stick
                                        state <- checkStick now context expected (FreeFlyController.MoveMovStick stick) state
                                    state <- checkStick now context (V3d(-1.0, y, 1.0)) FreeFlyController.ReleaseMovStick state
                                for key in verticalKeys do state <- up false key state
                                state <- state |> up false Keys.W |> up false Keys.A
                                Expect.isLessThan state.moveVec.Length 1E-12 $"{context}: releasing keys and triggers leaves no drift"
                                Expect.equal (flags state) stopped $"{context}: shifted and horizontal flags clear")
            }
            test "Stick-only movement retains scaling and vertical values" {
                withFrozenClock (fun now ->
                    for name, seed in states do
                        for exponential in [false; true] do
                            for y in [-2.75; -0.0; 0.0; 3.5] do
                                let mutable state = { seed with moveVec = V3d(0.0, y, 0.0); freeFlyConfig = { seed.freeFlyConfig with touchScalesExponentially = exponential } }
                                for distance in [0.0; 0.25; 0.5; 1.0; 1.4] do
                                    for angle in [0.0; 90.0; -90.0; 180.0; -135.0; 361.0] do
                                        let stick = { distance = distance; angle = angle }
                                        let vector = stickVector exponential stick
                                        state <- checkStick now name (V3d(vector.X, y, vector.Z)) (FreeFlyController.MoveMovStick stick) state
                                state <- checkStick now name (V3d(0.0, y, 0.0)) FreeFlyController.ReleaseMovStick state
                                Expect.equal (System.BitConverter.DoubleToInt64Bits state.moveVec.Y) (System.BitConverter.DoubleToInt64Bits y) "Release preserves signed vertical zero")
            }
        ]
