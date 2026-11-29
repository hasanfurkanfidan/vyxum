// Client for the update API (/api/update). Messages are resource keys with the `update.` prefix.
import { apiGet, apiPost, ApiError, NetworkError, REQUEST_HEADER, isCodedError, RuleError, type RequestOptions } from './api';

export interface StagedUpdate {
  version: string;
  minimumVersion: string | null;
  createdUtc: string;
  sizeBytes: number;
  fileName: string;
}

export interface LastUpdate {
  /** `started`, `completed` or `notfinished`. */
  status: string;
  fromVersion: string;
  toVersion: string;
  startedUtc: string;
  completedUtc: string | null;
  backupId: string | null;
}

export interface UpdateStatus {
  currentVersion: string;
  maxPackageBytes: number;
  /** False on a system where the application cannot start the setup (then only the check works). */
  canInstall: boolean;
  staged: StagedUpdate | null;
  last: LastUpdate | null;
}

export function getUpdateStatus(options?: RequestOptions): Promise<UpdateStatus> {
  return apiGet<UpdateStatus>('/api/update', options);
}

/** Sends the file as the raw request body and returns what the server verified. Refusals come as a `RuleError`. */
export async function uploadUpdate(file: File): Promise<StagedUpdate> {
  let response: Response;
  try {
    response = await fetch('/api/update/package', {
      method: 'POST',
      headers: { [REQUEST_HEADER]: '1', 'Content-Type': 'application/octet-stream' },
      body: file,
      credentials: 'same-origin',
    });
  } catch (error) {
    throw new NetworkError(error);
  }
  if (!response.ok) {
    let body: unknown;
    try {
      body = await response.json();
    } catch {
      body = undefined;
    }
    throw isCodedError(body) ? new RuleError(response.status, body) : new ApiError(`Request failed with status ${response.status}.`, response.status, body);
  }
  return (await response.json()) as StagedUpdate;
}

export async function discardUpdate(): Promise<void> {
  await fetch('/api/update/package', { method: 'DELETE', headers: { [REQUEST_HEADER]: '1' }, credentials: 'same-origin' });
}

/** Starts the install; the server refuses a request without `confirm: true`. */
export function installUpdate(): Promise<LastUpdate> {
  return apiPost<LastUpdate>('/api/update/install', { confirm: true });
}
