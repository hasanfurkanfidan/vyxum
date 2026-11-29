// Client for the backup API (/api/backups). Messages are resource keys with the `backup.` prefix.
import { apiGet, apiPost, type RequestOptions } from './api';
import type { DatabaseProvider } from './setup';

export interface BackupItem {
  /** The file name; the only way a backup is named to the server. */
  id: string;
  /** UTC time the backup was written. */
  createdAt: string;
  /** `nightly`, `manual`, `migration`, `beforerestore`, `beforesetup`, or another reason. */
  reason: string;
  sizeBytes: number;
}

export interface BackupList {
  /** False on another computer, and for a person without the permission: no buttons are shown. */
  canManage: boolean;
  provider: DatabaseProvider;
  /** Local folder with the backups and the backup list; null for another computer. */
  directory: string | null;
  /** SQL Server: the folder the SQL Server service writes to, when one is configured. */
  sqlServerDirectory: string | null;
  nightly: { enabled: boolean; time: string; keepCount: number };
  lastNightly: { at: string; succeeded: boolean; errorCode: string | null } | null;
  backups: BackupItem[];
}

export function getBackups(options?: RequestOptions): Promise<BackupList> {
  return apiGet<BackupList>('/api/backups', options);
}

export function createBackup(): Promise<BackupItem> {
  return apiPost<BackupItem>('/api/backups');
}

/** Restores the backup; the server refuses a request without `confirm: true`. */
export function restoreBackup(id: string): Promise<BackupItem> {
  return apiPost<BackupItem>(`/api/backups/${encodeURIComponent(id)}/restore`, { confirm: true });
}

const knownReasons = ['nightly', 'manual', 'migration', 'beforerestore', 'beforesetup', 'beforeupdate'] as const;

/** Resource key of the words for a backup's reason. */
export function reasonKey(reason: string): string {
  return (knownReasons as readonly string[]).includes(reason) ? `backup.Reason.${reason}` : 'backup.Reason.other';
}

/** A size in kilobytes or megabytes for the culture ("1,5 MB"); the unit is localized by the browser. */
export function formatSize(bytes: number, culture: string): string {
  const megabytes = bytes / (1024 * 1024);
  const unit = megabytes >= 1 ? 'megabyte' : 'kilobyte';
  const value = megabytes >= 1 ? megabytes : Math.max(bytes / 1024, 0.1);
  return new Intl.NumberFormat(culture, { style: 'unit', unit, unitDisplay: 'short', maximumFractionDigits: 1 }).format(value);
}
