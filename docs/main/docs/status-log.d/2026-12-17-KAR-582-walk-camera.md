### KAR-582: on foot the camera starts about 6 m behind the player (2026-12-17)

**What.** Owner report: on foot the camera looked about 2 m behind the player; it should be more
like 6 m.

- **Measured first (headless, new verb `test.camera.distance`).** The play camera was 13.1 m from
  the player in the hover and 3.4 m on foot. The follow camera starts at zoom state
  `CameraDistance` 0.25, which is 13 m for the hover. On foot `MainPlayModule` scaled that by 0.25,
  giving 3.3 m.
  - The existing zoom tests assumed the field's 0.15, which gives 1.97 m on foot. The game never
    starts there: `OnModuleActivate` sets the zoom to `CameraDistance`.
- **Fix.** The on-foot scale is now `MainPlayModule.FootDistanceScale` = 0.46, sent in the
  invariant culture. That puts the camera 6.0 m behind (measured 6.1 m). The hover is unchanged
  (13.1 m). The wheel now zooms in to 2.3 m on foot instead of 1.25 m.
- **Tests.**
  - `FollowCameraZoomTests` pins the start distances: hover 13 m, walker 5.5–6.5 m. It also checks
    by source scan that `MainPlayModule` sends the named constant.
  - The game script `camera-distance` (CI lane A) checks the real camera: 12–13.9 m behind the
    hover and 5.5–6.9 m behind the walker. With the old 0.25 it fails (3.4 m).
