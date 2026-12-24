import { createApiStore } from '@smart-sentinel-eye/shared/store';
import { camerasApi } from '@smart-sentinel-eye/shared/api/cameras.api';
import { layoutsApi } from '@smart-sentinel-eye/shared/api/layouts.api';
import { overlaysApi } from '@smart-sentinel-eye/shared/api/overlays.api';
import { streamsApi } from '@smart-sentinel-eye/shared/api/streams.api';
import { systemVariablesApi } from '@smart-sentinel-eye/shared/api/systemVariables.api';
import { wallsApi } from '@smart-sentinel-eye/shared/api/walls.api';

// Single Redux store per app (ADR-0075). Kiosk-web consumes the read
// sides of every API it touches; no mutations originate here.
export const store = createApiStore([camerasApi, layoutsApi, overlaysApi, streamsApi, systemVariablesApi, wallsApi]);

export type RootState = ReturnType<typeof store.getState>;
export type AppDispatch = typeof store.dispatch;
