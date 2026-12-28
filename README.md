# GorillaLocomotionX

A small, standalone Unity 6 / OpenXR adaptation of the MIT-licensed
[Another-Axiom/GorillaLocomotion](https://github.com/Another-Axiom/GorillaLocomotion)
arm-driven locomotion code. This is an independent fork, not an official
Gorilla Tag SDK, and contains no game assets, models, or scenes.

## What's included

- [`LocomotionPlayer.cs`](Unity6/LocomotionPlayer.cs) - a tracked-camera motor with independent hand contacts,
  raw grip poses, collision-constrained hand targets, release hysteresis,
  bounded push/jump velocity, gravity, snap turning and optional contact haptics.
- [`AdaptedCollisionCore.cs`](Unity6/AdaptedCollisionCore.cs) - the upstream-inspired iterative collision
  sphere-cast algorithm, adapted to accept filtered casts and return contact
  information without relying on a scene singleton.

## Unity setup

1. Copy the two scripts from `Unity6/` into a Unity 6 project's `Assets` folder. Enable XR
   Plug-in Management and OpenXR for your target platform. On Quest, use the
   Android platform and an appropriate OpenXR controller interaction profile
   (e.g. Oculus Touch Controller Profile). Enable the Input System for optional
   desktop controls.
2. Create an empty tracking-root GameObject at the floor, with scale
   `(1, 1, 1)`. Attach `GorillaLocomotionX.LocomotionPlayer` (Unity adds its
   CharacterController). Create a Camera as its **direct child** and assign
   `Eyes`. Do not stack a second tracking driver, XR Origin locomotion
   provider, Rigidbody motor or Tracked Pose Driver on this same root/camera.
3. Optionally create four empty transforms: assign `Left Target` /
   `Right Target` to collision-constrained arm/IK markers, and `Left Raw Target`
   / `Right Raw Target` to the actual controller poses. Your avatar/IK and
   object-grab scripts can consume these transforms separately. The motor
   also works without these marker objects.
4. Put solid static terrain and climbable surfaces in a dedicated layer
   (or use Default for a minimal test). Assign this layer to `Surfaces`. Put
   the player/avatar and movable physics props on separate layers excluded
   from `Surfaces`, or add them to `Excluded Layers`. Use Unity's Physics
   layer collision matrix to prevent the player's CharacterController from
   colliding with objects that should not physically block the head; cast
   filtering alone does not change CharacterController collision rules.
   Dynamic rigidbodies, triggers and player hierarchy colliders cannot become
   locomotion hand-support surfaces. Extra avatar/prop hierarchies can be
   explicitly assigned to `Ignored Roots` / `Ignored Colliders`.
5. Confirm Floor tracking is supported by your XR runtime. The root requests
   Floor origin and uses metres 1:1; it does not automatically resize the
   player. The exposed device-origin eye-height fallback is only for runtimes
   without usable Floor tracking.
6. Enter Play mode and use controller motion against the floor or walls to
   move. Pull a hand away to release its contact. The motor moves opposite the
   planted hand and preserves a bounded push impulse on release. The right
   thumbstick snap-turns by default; disable `Snap Turn` if desired. No
   continuous thumbstick walking is applied in XR mode.

The default hand radius, reach, release distance, velocity limit and jump
multiplier are editable in the Inspector. Adjust them to your avatar and
comfort needs. Set `Fall Reset Y` below the lowest walkable level or disable
`Reset When Falling`.

## Integration hooks

- `TryGetTrackedHand(bool forLeftHand, out Vector3 position, out Quaternion rotation)`
  returns raw world-space tracking independent of the constrained visual hand.
- `IsHandTracked(bool)`, `IsHandTouching(bool)`, `CurrentVelocity` and
  `PushVelocity` expose tracking/contact state and motion.
- `SetHandHolding(bool forLeftHand, bool held)` temporarily releases and
  suppresses locomotion support while a hand is grabbing an object. Call
  again with `false` when released. Object grabbing itself is not included.
- `ReleaseHandSupport(bool)`, `HandContact` and `TeleportTo(position, rotation)`
  are available for integration and sound/interaction hooks.

With no XR headset active, the optional desktop fallback is WASD, right mouse
look, Ctrl crouch and Space jump. `Scene Hand Testing` allows manually moving
assigned hand targets in the Scene view. Unity Editor-only probe methods
exercise the same collision and XR-frame logic for automated local tests.

## Status

Both standalone scripts compile against Unity 6 reference assemblies with the editor and runtime Input System configurations, and with the runtime legacy-input configuration.

The collision and locomotion logic is extracted from an editor-tested Unity 6
prototype. This standalone extraction is not yet independently validated on a
physical headset or across different XR runtimes. Test tracking, hand release,
collision and comfort on your intended headset before using it in production.
No claim of compatibility with every Unity version or controller is made.

## License

MIT. Original copyright (c) 2021 Another-Axiom. See the repository
`LICENSE` file, which retains the original copyright and permission notice.

