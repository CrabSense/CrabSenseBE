# Media storage layout

New Google Drive uploads are routed by the backend. Existing MediaAsset IDs, StorageKey values, and URLs remain unchanged; no migration, move, or deletion is performed.

Configure distinct public and private folder IDs: `GoogleDrive:SharedFolderId` and `GoogleDrive:PrivateFolderId` (or `GOOGLE_DRIVE_SHARED_FOLDER_ID` and `GOOGLE_DRIVE_PRIVATE_FOLDER_ID`). The private root must be accessible to the service account and must not have public permissions. For private uploads use a Drive configuration with writable storage quota (e.g. Shared Drive). Apps Script is only used for small explicitly public uploads. Do not enable public sharing on the private folder to resolve quota problems.

| Root | Contents |
| --- | --- |
| 01_NhapHang | Inbound lots |
| 02_NuoiCua | Farm, area, row, box, crab and related events. Rail stills: area/row/box/YYYY/MM/DD/KhungRay/{rail}/{run} |
| 03_GhiHinh | Camera videos, area/row/camera/YYYY/MM/DD/source |
| 04_PhanTichNuoc | Existing water analysis run or batch/chemical/Raw |
| 05_ThuHoach | Harvest evidence |
| 06_KhoDongLanh | Frozen lots |
| 07_ThietBi | Equipment |
| 08_NguoiDung | User media |
| 09_AI | Reserved for future AI dataset/prediction contracts |
| 10_HeThong | Logs |
| 99_TamThoi | Unassociated images |

Dates in new camera, water and rail paths are UTC. Camera runtime uploads derive location, start time and mode from the server-side execution and schedule; the agent need not know the path. Rail stills are placed by the backend from the stopped box and run; Kiosk does not pick the Drive folder. A water upload linked to an already-created run resolves by its batch and analyte. Samples uploaded before a run exists still use their existing upload contract; linking or reorganizing these samples requires a separate batch-aware upload feature. No new automatic deletion policy is introduced by this change. Existing camera retention policies remain authoritative. Public legacy upload routes retain their existing sharing behavior.

Before deployment: confirm distinct public/private roots, service-account quota and permissions, test a public image, a private crab image and a scheduled MP4; verify download via authenticated API and verify old files remain readable.

## Batch capture and inventory extension

Use multipart field `file` at POST `/api/areas/{areaId}/water-analysis/batches/{batchId}/channels/{analyte}/sample` after the channel reaches the capture step. The backend derives the camera from the valid calibration and the folder from the batch. Pass the returned media ID to the existing capture confirmation endpoint. Existing device-image uploads remain supported. A dedicated batch sample cannot be published or confirmed for another channel. The file stays in its original folder after analysis; no second copy is written.

GET `/api/system/media-storage/summary` is restricted to the platform role. Its counts and bytes come from registered MediaAssets, grouped by provider, media category and share state. These are not live Google Drive quota readings and do not include unregistered/orphan objects. No automated orphan deletion is enabled.

## Production readiness

System administrators can call `GET /api/system/media-storage/readiness` to check configured roots, folder type, write capability metadata and public permissions without uploading or deleting anything. A metadata-ready result does not prove storage quota or a successful write; test private image and video upload with the actual runtime credentials before relying on recording. Folder creation is serialized within a backend instance to avoid concurrent first-upload duplicates; multiple independently deployed instances still need coordination. Permission checks inspect every result page. No Drive secrets or raw provider errors are returned.
