import { useEffect, useRef, useState } from 'react';

const personalPaths = {
  balance: 'me/balance',
  investments: 'me/investments',
  applications: 'me/applications',
  payments: 'me/payments',
} as const;
type Section = keyof typeof personalPaths;
type Destination = Section | 'properties' | 'market' | 'rental-income';
import { readScenario, type Scenario } from "../components/AssistantScenarioCard";

type Allocation = { currency: 'USD'; demo: boolean; items: { label: string; value: number }[] };

function readAllocation(value: unknown): Allocation | undefined {
  if (!value || typeof value !== 'object') return;
  const card = value as Allocation;
  if (card.currency === 'USD' && typeof card.demo === 'boolean' && Array.isArray(card.items) &&
    card.items.length > 0 && card.items.every(item => item && typeof item.label === 'string' && Number.isFinite(item.value))) return card;
}

function readComparisonPair(value: unknown): [string, string] | undefined {
  if (!Array.isArray(value) || value.length !== 2 || value[0] === value[1] ||
      !value.every(id => typeof id === 'string' && /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(id))) return;
  return [value[0], value[1]];
}

type Message = { russian?: boolean; question: string; answer?: string; destination?: Destination; unknown?: boolean; sources?: string[]; allocation?: Allocation; forecast?: Scenario; comparisonPropertyIds?: [string, string] };
type FaqAnswer = { status: 'answered' | 'unknown' | 'language_changed' | 'consent_required' | 'faq_fallback' | 'retry_later'; topic: string | null; answer: string; language?: string; conversationId?: string; sources?: string[]; allocation?: unknown; forecast?: unknown; comparisonPropertyIds?: unknown };
type AccountItem = { shares?: number; investedAmount?: number; requestedShares?: number; status?: string | number; walletAmount?: number; walletCurrency?: string; createdAt: string };
type AccountAnswer = { balance?: number; currency?: string; status?: string; items?: AccountItem[] };

export const faqQuestions = [
  'Property details',
  'Property photos',
  'Payment plan',
] as const;

const english = {
  title: 'AI Assistant', faq: 'Frequently asked questions', account: 'My account',
  balance: 'Wallet balance', investments: 'My investments', applications: 'My applications',
  payments: 'My payments', properties: 'Properties', market: 'Marketplace', 'rental-income': 'Rental income', prompt: 'Ask about OwnersClub', send: 'Send',
  pending: 'Getting an answer…', signIn: 'Sign in again',
  expired: 'Your session has expired. Sign in again to continue.',
  forbidden: 'The assistant is unavailable for this account.',
  limited: 'Too many requests. Wait a minute and try again.',
  network: 'Could not reach the assistant. Check your connection and try again.',
  timeout: 'The assistant took too long to respond. Please try again.',
  unavailable: 'The assistant is temporarily unavailable. Please try again.',
  noItems: 'No records found.', demoPayments: 'Payments are unavailable in Demo mode.',
  shares: 'shares', latest: 'Latest records (up to 25)',
};

class HttpError extends Error {
  constructor(readonly status: number) { super(String(status)); }
}

function accountText(section: Section, data: AccountAnswer) {
  const copy = english;
  const locale = 'en-US';
  const money = (value: number, currency = 'USD') =>
    new Intl.NumberFormat(locale, { style: 'currency', currency }).format(value);
  if (section === 'balance' && typeof data.balance === 'number') return money(data.balance, data.currency);
  if (data.status === 'unavailable_in_demo') return copy.demoPayments;
  if (!Array.isArray(data.items)) throw new HttpError(502);
  if (!data.items.length) return copy.noItems;
  const statuses: Record<string, string> = { pending: 'Pending', accepted: 'Accepted', partial: 'Partially accepted', rejected: 'Rejected', carried: 'Carried over',
        credited: 'Credited', failed: 'Failed', cancelled: 'Cancelled', confirmed: 'Confirmed' };
  const lines = data.items.map(item => {
    const date = new Date(item.createdAt).toLocaleDateString(locale);
    const shares = item.shares ?? item.requestedShares;
    const amount = item.investedAmount ?? item.walletAmount;
    return [date, shares === undefined ? null : `${shares} ${copy.shares}`,
      amount === undefined ? null : money(amount, item.walletCurrency),
      typeof item.status === 'string' && Object.prototype.hasOwnProperty.call(statuses, item.status.toLowerCase())
        ? statuses[item.status.toLowerCase()] : item.status].filter(value => value != null).join(' · ');
  });
  return [copy.latest, ...lines].join('\n');
}

export function useAssistant(baseUrl: string, token: string) {
  const [messages, setMessages] = useState<Message[]>([]);
  const [allowExternal, setAllowExternal] = useState(false);
  const [russian, setRussian] = useState(false);
  const conversation = useRef<string | undefined>(undefined);
  const [error, setError] = useState<keyof typeof english>();
  const [pending, setPending] = useState(false);
  const active = useRef<AbortController | null>(null);
  const copy = english;

  useEffect(() => () => {
    active.current?.abort();
    active.current = null;
  }, []);

  async function send(text: string, section?: Section, propertyId?: string) {
    const question = text.trim();
    if (!question || question.length > 400 || active.current || error === 'expired') return;
    const controller = new AbortController();
    active.current = controller;
    let timedOut = false;
    const timer = setTimeout(() => {
      timedOut = true;
      controller.abort();
    }, 20000);
    setError(undefined);
    setPending(true);
    setMessages(previous => [...previous, { question }]);

    try {
      const path = section ? personalPaths[section] : 'ask';
      const response = await fetch(`${baseUrl.replace(/\/+$/, '')}/assistant/${path}`, {
        method: section ? 'GET' : 'POST',
        credentials: 'omit',
        headers: {
          Accept: 'application/json',
          Authorization: `Bearer ${token}`,
          ...(section ? {} : { 'Content-Type': 'application/json' }),
        },
        body: section ? undefined : JSON.stringify({ text: question, conversationId: conversation.current, allowExternal: allowExternal && !propertyId, propertyId }),
        signal: controller.signal,
      });
      if (!response.ok) throw new HttpError(response.status);
      const data = await response.json();
      if (active.current !== controller) return;
      let result: Message;
      if (section) {
        result = { question, answer: accountText(section, data), destination: section };
      } else {
        const { answer, topic, status, conversationId, language, sources, forecast, allocation, comparisonPropertyIds } = data as FaqAnswer;
        if (typeof answer !== 'string') throw new HttpError(502);
        conversation.current = conversationId;
        setRussian(language === 'ru');
        const destination = topic && ['properties', 'property-images', 'payment-plan', 'purchase-plan'].includes(topic)
          ? 'properties' : topic === 'market' || topic === 'rental-income' ? topic : topic && Object.prototype.hasOwnProperty.call(personalPaths, topic) ? topic as Section : undefined;
        result = { question, answer, russian: language === 'ru', destination, sources, allocation: readAllocation(allocation), forecast: readScenario(forecast),
          comparisonPropertyIds: readComparisonPair(comparisonPropertyIds), unknown: status === 'unknown' || status === 'faq_fallback' };
      }
      setMessages(previous => [...previous.slice(0, -1), result]);
    } catch (failure) {
      if (active.current !== controller) return;
      const status = failure instanceof HttpError ? failure.status : 0;
      setError(timedOut || status === 504 ? 'timeout' : status === 401 ? 'expired' :
        status === 403 ? 'forbidden' : status === 429 ? 'limited' : status ? 'unavailable' : 'network');
    } finally {
      clearTimeout(timer);
      if (active.current === controller) {
        active.current = null;
        setPending(false);
      }
    }
  }

  async function reset() {
    if (active.current) return false;
    const controller = new AbortController();
    active.current = controller;
    setPending(true);
    const timer = setTimeout(() => controller.abort(), 20000);
    try {
      if (conversation.current) {
        const response = await fetch(`${baseUrl.replace(/\/$/, '')}/assistant/conversations/${conversation.current}`, {
          method: 'DELETE', headers: { Authorization: `Bearer ${token}` }, signal: controller.signal,
        });
        if (!response.ok) throw new HttpError(response.status);
      }
      if (active.current !== controller) return false;
      conversation.current = undefined;
      setMessages([]);
      setAllowExternal(false);
      setError(undefined);
      return true;
    } catch (failure) {
      if (active.current === controller) setError(failure instanceof HttpError && failure.status === 401 ? 'expired' : 'unavailable');
      return false;
    } finally {
      clearTimeout(timer);
      if (active.current === controller) {
        active.current = null;
        setPending(false);
      }
    }
  }

  return { russian, reset, messages, allowExternal, setAllowExternal, error, pending, copy, send, sections: Object.keys(personalPaths) as Section[] };
}
