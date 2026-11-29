// Client for the support bundle API (/api/support). Messages are resource keys with the `support.` prefix.
import { apiGet, ApiError, NetworkError, REQUEST_HEADER, isCodedError, RuleError } from './api';

export function getSupportStatus(options?: { signal?: AbortSignal }): Promise<{ canCreate: boolean }> {
  return apiGet<{ canCreate: boolean }>('/api/support', options);
}

/** The file name from a `Content-Disposition: attachment; filename="..."` header, or a fallback. */
export function bundleFileName(header: string | null): string {
  const match = header ? /filename="?([^";]+)"?/i.exec(header) : null;
  return match?.[1] ?? 'vyxum-support.zip';
}

/**
 * Asks the server for the support bundle and hands the zip to the browser as a download. Returns the file name.
 * The zip is streamed by the server and never stored there.
 */
export async function downloadSupportBundle(): Promise<string> {
  let response: Response;
  try {
    response = await fetch('/api/support/bundle', { method: 'POST', headers: { [REQUEST_HEADER]: '1' }, credentials: 'same-origin' });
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
  const name = bundleFileName(response.headers.get('Content-Disposition'));
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
  return name;
}
