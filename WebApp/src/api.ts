import { demoTopUpContract } from './financial-contracts';
import { isAdminSession } from './admin-contracts';
import { jwtOwner } from './purchase-intent';
import { parseJwt, isExpired, normalizeSession } from './session';
import type { Session } from './types';
import { authPaths, confirmationPath, registrationPayload, resetPayload, forgotPayload, type Registration } from './onboarding-contracts';

// Public onboarding never attaches a session token or replays a mutation.
export const loadCaptcha = () => request<{id:string;expression:string}>(authPaths.captcha);
export const register = (form:Registration) => request(authPaths.register, undefined, registrationPayload(form));
export const forgotPassword = (email:string) => request(authPaths.forgot, undefined, forgotPayload(email));
export const resetPassword = (token:string,password:string,confirm:string) => request(authPaths.reset, undefined, resetPayload(token,password,confirm));
export const confirmEmail = (token:string) => request(confirmationPath(token));

export const API_BASE_URL = (import.meta.env.VITE_API_BASE_URL?.trim() || 'https://sell-estate.onrender.com/api').replace(/\/+$/, '');
const KEY = 'ownersclub.web.session.v1';
const listeners = new Set<() => void>();
let session: Session | null = null;
try { const raw = localStorage.getItem(KEY); if (raw) session = normalizeSession(JSON.parse(raw)); } catch { try { localStorage.removeItem(KEY); } catch { /* Storage can be disabled by the browser. */ } }
export const getSession = () => session;
export const subscribeSession = (fn: () => void) => { listeners.add(fn); return () => { listeners.delete(fn); }; };
function save(value: Session | null) {
  // Do not report a persisted sign-in if browser storage failed.
  if (value) localStorage.setItem(KEY, JSON.stringify(value)); else { try { localStorage.removeItem(KEY); } catch { /* Always clear the in-memory session on sign-out. */ } }
  session = value; listeners.forEach(fn => fn());
}
window.addEventListener('storage', event => {
  if (event.key !== KEY && event.key !== null) return;
  try { session = event.newValue ? normalizeSession(JSON.parse(event.newValue)) : null; } catch { session = null; }
  listeners.forEach(fn => fn());
});
export class ApiError extends Error {
  status: number;
  constructor(message: string, status: number) { super(message); this.status = status; }
}
async function request<T>(path: string, token?: string, body?: unknown, signal?: AbortSignal, method?: string, extraHeaders?: Record<string, string>, readOnly = false): Promise<T> {
  const controller = new AbortController();
  const cancel = () => controller.abort();
  if (signal?.aborted) cancel();
  signal?.addEventListener('abort', cancel, { once: true });
  const timer = setTimeout(cancel, 45000);
  try {
    const response = await fetch(`${API_BASE_URL}${path}`, {
      method: method || (body === undefined ? 'GET' : 'POST'), credentials: 'omit', signal: controller.signal,
      headers: { ...extraHeaders, Accept: 'application/json', ...(body === undefined ? {} : { 'Content-Type': 'application/json' }), ...(token ? { Authorization: `Bearer ${token}` } : {}) },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    const raw = await response.text();
    let data: unknown;
    try { data = raw ? JSON.parse(raw) : undefined; } catch { data = response.headers.get('content-type')?.includes('text/plain') ? raw : undefined; }
    if (!response.ok) {
      if (response.status === 401 && token && session?.accessToken === token && body !== undefined && !readOnly) save(null);
      const detail = data && typeof data === 'object' ? data as Record<string, unknown> : {};
      throw new ApiError(typeof detail.message === 'string' ? detail.message : typeof detail.title === 'string' ? detail.title : response.status === 403 ? 'Access is unavailable for this account. Check your account status or sign in again.' : `Request failed (${response.status}). Please try again.`, response.status);
    }
    if ((raw || body === undefined) && data === undefined) throw new ApiError('The API returned an unexpected response format.', response.status);
    return data as T;
  } catch (error) {
    if (signal?.aborted) throw error;
    if (error instanceof ApiError) throw error;
    throw new ApiError(controller.signal.aborted ? 'The request timed out. The server may be waking up; please retry.' : 'Cannot reach the API. Check your connection. The server may also need to allow this website (CORS).', 0);
  } finally { clearTimeout(timer); signal?.removeEventListener('abort', cancel); }
}
let refreshing: Promise<Session | null> | null = null;
async function refresh(): Promise<Session | null> {
  if (refreshing) return refreshing;
  const before = session;
  if (!before?.refreshToken || before.isDemo) { save(null); return null; }
  refreshing = (async () => {
    try {
      const result = await request('/auth/refresh', undefined, { refreshToken: before.refreshToken });
      if (session !== before) return session;
      const next = normalizeSession(result, before);
      if (!next.refreshToken) throw new ApiError('The API did not return a refresh token.', 401);
      save(next); return next;
    } catch (error) {
      if (session === before && (!(error instanceof ApiError) || error.status === 401 || error.status === 403)) save(null);
      throw error;
    }
  })();
  try { return await refreshing; } finally { refreshing = null; }
}
export function api<T>(path: string, signal?: AbortSignal): Promise<T> {
  return readApi(path, signal);
}

export function requestPlanner(propertyId: string, body: unknown, signal: AbortSignal) {
  return readApi<{ forecast: unknown; rateSource: string | null; ratesAsOf: string | null }>(
    '/investment-planner/' + encodeURIComponent(propertyId), signal, body);
}

export function requestInvestmentForecast(propertyId: string, body: unknown, signal: AbortSignal) {
  return readApi<unknown>(`/properties/${encodeURIComponent(propertyId)}/investment-forecast`, signal, body);
}

export function requestAssistantForecast(propertyId: string, body: unknown, signal: AbortSignal) {
  return readApi<{ text?: unknown; chart?: unknown }>(`/assistant/investment-forecast/${encodeURIComponent(propertyId)}`, signal, body);
}

async function readApi<T>(path: string, signal?: AbortSignal, body?: unknown): Promise<T> {
  let current = session;
  const requestedUserId = current?.user.id;
  const requestedDemo = current?.isDemo;
  if (current && isExpired(current)) current = await refresh();
  if (!current) throw new ApiError('Your session has expired. Please sign in again.', 401);
  if (current.user.id !== requestedUserId || current.isDemo !== requestedDemo) throw new ApiError('The active account changed. Please reload this page.', 401);
  try { return await request<T>(path, current.accessToken, body, signal, undefined, undefined, true); }
  catch (error) {
    if (!(error instanceof ApiError) || error.status !== 401 || signal?.aborted) throw error;
    // Another concurrent request may already have rotated the token.
    const next = session !== current ? session : await refresh();
    if (!next || next.user.id !== current.user.id || next.isDemo !== current.isDemo) throw error;
    try { return await request<T>(path, next.accessToken, body, signal, undefined, undefined, true); }
    catch (retryError) { if (retryError instanceof ApiError && retryError.status === 401 && session === next) save(null); throw retryError; }
  }
}
export async function signIn(email: string, password: string) {
  const data = await request('/auth/login', undefined, { email: email.trim(), password });
  save(normalizeSession(data));
}
// Never replay a possibly accepted KYC upload.
export async function uploadKyc(expected: Session, body: { userId: string; type: string; base64File: string; status: string }) {
  let current = session;
  const matches = (value: Session | null) => value?.user.id === expected.user.id && value?.isDemo === expected.isDemo;
  if (!matches(current) || body.userId !== expected.user.id) throw new ApiError('The active account changed. Reload before uploading.', 401);
  if (current && isExpired(current)) current = await refresh();
  if (!current || !matches(current)) throw new ApiError('Your session has expired. Please sign in again.', 401);
  return request('/kyc/upload', current.accessToken, body);
}
export async function signOut() {
  const previous = session; save(null);
  if (previous?.refreshToken) {
    try { await request('/auth/logout', undefined, { refreshToken: previous.refreshToken }); }
    catch { return 'Signed out on this device. The server could not revoke the session; it will expire automatically.'; }
  }
}

// Account writes are scoped to the captured identity and are never automatically replayed.
export async function updateProfile(expected: Session, body: { fullName: string; email: string; phoneNumber: string; address: string }) {
  let current = session;
  const matches = (value: Session | null) => value?.user.id === expected.user.id && value?.isDemo === expected.isDemo;
  if (!matches(current)) throw new ApiError('The active account changed. Reload before saving.', 401);
  if (current && isExpired(current)) current = await refresh();
  if (!current || !matches(current)) throw new ApiError('Your session has expired. Please sign in again.', 401);
  return request(`/users/${encodeURIComponent(current.user.id)}/update-profile`, current.accessToken, body);
}


// Community messages are explicit user actions; never replay a POST after a 401.
export async function communityWrite(expected: Session, action: 'chat' | 'invite', body: {recipientId: string; content: string} | {email: string}) {
  let current = session;
  const matches = (value: Session | null) => value?.user.id === expected.user.id && value?.isDemo === expected.isDemo;
  if (expected.isDemo || !matches(current)) throw new ApiError('This action is unavailable for the active account.', 403);
  if (current && isExpired(current)) current = await refresh();
  if (!current || current.isDemo || !matches(current)) throw new ApiError('Your session changed. Reload before sending.', 401);
  return request(action === 'chat' ? '/chat/send' : '/referrals/invite', current.accessToken, body);
}

// Only the audited sandbox top-up is allowed. Never replay a financial POST.
let financialPending = false;
export async function demoTopUp(expected: Session, amount: number) {
  if (financialPending) throw new ApiError('A top-up is already in progress. Check your transactions.', 409);
  financialPending = true;
  try {
  demoTopUpContract(expected, session, amount);
  let current = session;
  if (current && isExpired(current)) current = await refresh();
  const contract = demoTopUpContract(expected, current, amount);
  if (!current) throw new ApiError('Please sign in again.', 401);
  const result = await request<{message:string;walletBalance:number;isDemo:boolean}>(contract.path, current.accessToken, contract.body);
  demoTopUpContract(expected, session, amount);
  if (result?.isDemo !== true || !Number.isFinite(result.walletBalance) || typeof result.message !== 'string') throw new ApiError('Unexpected sandbox response. Check your transaction history.', 0);
  window.dispatchEvent(new Event('financial-data-changed'));
  return result;
  } finally { financialPending = false; }
}


// Explicit authenticated writes: verify the captured account, refresh before sending, never replay.
export async function accountWrite(expected: Session, path: string, body: unknown) {
  let current = session;
  const matches = (value: Session | null) => value?.user.id === expected.user.id && value?.isDemo === expected.isDemo;
  if (!matches(current)) throw new ApiError('The active account changed. Please reload.', 401);
  if (current && isExpired(current)) current = await refresh();
  if (!current || !matches(current)) throw new ApiError('Your session expired. Please sign in again.', 401);
  const result = await request<unknown>(path, current.accessToken, body);
  if (!matches(session)) throw new ApiError('The active account changed. Check history before retrying.', 401);
  return result;
}
export async function financialWrite(expected: Session, path: string, body: unknown) {
  if (financialPending) throw new ApiError('Another operation is in progress. Check history before retrying.', 409);
  financialPending = true;
  try { return await accountWrite(expected, path, body); }
  finally { financialPending = false; }
}

// Private documents use the same captured-account checks, without tokens in URLs.
export async function paymentDocument(expected: Session, paymentId: string, fileId?: string, form?: FormData) {
  let current = session;
  const matches = () => current && !current.isDemo && current.user.id === expected.user.id && session?.user.id === expected.user.id;
  if (!matches()) throw new ApiError('Your session changed. Reload this page.', 401);
  if (current && isExpired(current)) current = await refresh();
  if (!matches() || !current) throw new ApiError('Please sign in again.', 401);
  const path = `/payments/${encodeURIComponent(paymentId)}/evidence${fileId ? `/${encodeURIComponent(fileId)}/file` : ''}`;
  const response = await fetch(API_BASE_URL + path, {method:form?'POST':'GET', body:form,
    credentials:'omit', cache:'no-store', headers:{Authorization:`Bearer ${current.accessToken}`}, signal:AbortSignal.timeout(60000)});
  if (!response.ok) throw new ApiError('Document unavailable or rejected. PDF/JPEG/PNG, 5 MiB, maximum 5 files; request must remain open.',response.status);
  if (!matches()) throw new ApiError('Your session changed.',401);
  return form ? response.json() : response.blob();
}

// A closed action list, current admin session and no automatic POST retries.
export async function adminWrite(expected: Session, action: 'role' | 'block' | 'unblock' | 'approve', id: string, role?: number) {
  let current = session;
  const allowed = () => isAdminSession(current) && current?.user.id === expected.user.id && isAdminSession(expected);
  if (!allowed()) throw new ApiError('Administrator access is required.', 403);
  if (current && isExpired(current)) current = await refresh();
  if (!allowed() || !current) throw new ApiError('Your administrator session changed. Reload this page.', 403);
  const target = encodeURIComponent(id);
  if (!id || (action !== 'approve' && id === current.user.id)) throw new ApiError('You cannot change your own account here.', 403);
  if (action === 'role' && role !== 0 && role !== 1) throw new ApiError('Only Investor and Moderator roles are available here.', 403);
  const path = action === 'role' ? `/admin/users/${target}/set-role` : action === 'approve' ? `/kyc/${target}/approve` : `/users/${target}/${action}`;
  return request(path, current.accessToken, action === 'role' ? { role } : {});
}

// Property writes use a closed route set and never replay after an uncertain response.
export async function approveForecastRates(expected: Session, propertyId: string | undefined, body: unknown) {
  let current = session;
  const allowed = () => isAdminSession(expected) && isAdminSession(current) && current?.user.id === expected.user.id;
  if (!allowed()) throw new ApiError('Administrator access is required.', 403);
  if (current && isExpired(current)) current = await refresh();
  if (!allowed() || !current) throw new ApiError('Your administrator session changed. Reload this page.', 403);
  const suffix = propertyId ? `?propertyId=${encodeURIComponent(propertyId)}` : '';
  await request(`/admin/forecast-rates${suffix}`, current.accessToken, body, undefined, 'PUT');
  if (session?.user.id !== expected.user.id || !isAdminSession(session))
    throw new ApiError('Account changed. Verify the saved state before retrying.', 403);
}

export async function propertyWrite(expected: Session, action: 'update' | 'add-image' | 'delete-image', id: string, body?: unknown) {
  let current = session;
  const allowed = () => isAdminSession(expected) && isAdminSession(current) && current?.user.id === expected.user.id;
  if (!allowed()) throw new ApiError('Administrator access is required.', 403);
  if (current && isExpired(current)) current = await refresh();
  if (!allowed() || !current || !id) throw new ApiError('Your administrator session changed. Reload this page.', 403);
  const target = encodeURIComponent(id);
  const path = action === 'delete-image' ? `/properties/images/${target}` : `/properties/${target}${action === 'add-image' ? '/images' : ''}`;
  const result = await request(path, current.accessToken, body, undefined, action === 'update' ? 'PUT' : action === 'delete-image' ? 'DELETE' : 'POST');
  if (!allowed() || session?.user.id !== expected.user.id || !isAdminSession(session)) throw new ApiError('Account changed. Verify the saved state before retrying.', 403);
  window.dispatchEvent(new Event('property-images-changed'));
  return result;
}

// The investment controller owns this UUID contract; deposit/marketplace writes do not use it.
export async function investmentWrite(expected: Session, body: unknown, id: string) {
  let current = session;
  const matches = (s: Session | null) => s?.user.id === expected.user.id && s?.isDemo === expected.isDemo;
  if (!matches(current)) throw new ApiError('The active account changed.', 401);
  if (current && isExpired(current)) current = await refresh();
  if (!current || !matches(current)) throw new ApiError('Sign in to the original account.', 401);
  if (jwtOwner(parseJwt(current.accessToken), true) !== expected.user.id.toLowerCase()) throw new ApiError('JWT account mismatch.', 401);
  const result = await request<{message:string}>('/investments/apply', current.accessToken, body, undefined, 'POST', {'Idempotency-Key':id});
  if (result?.message !== 'Application submitted') throw new ApiError('Unexpected purchase response. Retry the saved purchase.', 0);
  return result;
}
