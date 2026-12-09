import { Link, useParams } from 'react-router-dom';
import { Empty, Heading, Metric, Resource, useResource } from './ui';
import './admin.css';

interface CashFlowItem {
  date: string;
  propertyId?: string | null;
  propertyTitle?: string | null;
  kind: string;
  label: string;
  amount: number;
}

interface CashFlowPeriod {
  period: string;
  requiredOutflow: number;
  availableOnDate: number;
  shortfall: number;
  items: CashFlowItem[];
}

interface CashFlowForecast {
  superUserBalance: number;
  periods: CashFlowPeriod[];
}

const russian = typeof navigator !== 'undefined' && navigator.language.toLowerCase().startsWith('ru');
const copy = {
  forecast: russian ? 'Прогноз денежных потоков' : 'Finance forecast',
  forecastDescription: russian ? 'Прогноз сервера по остаткам плана оплаты и ожидаемым поступлениям. Только чтение.' : 'Server forecast of payment plan obligations and expected inflows. Read-only.',
  balance: russian ? 'Текущий баланс SuperUser' : 'Current SuperUser balance',
  balanceNote: russian ? 'Текущее значение из расчёта сервера; не подтверждает свободные средства.' : 'Current value returned by the server; it does not confirm available funds.',
  required: russian ? 'Требуется по планам оплаты' : 'Payment plan outflow',
  available: russian ? 'Доступно к дате' : 'Available by date',
  shortfall: russian ? 'Дефицит' : 'Shortfall',
  ok: russian ? 'Покрытие есть' : 'Covered',
  coverageUnknown: russian ? 'Покрытие не подтверждено' : 'Coverage not confirmed',
  eventUnknown: russian ? 'Тип не определён' : 'Type unknown',
  detail: russian ? 'Детали' : 'Details',
  openMonth: russian ? 'Открыть месяц' : 'Open month',
  noPeriods: russian ? 'Нет прогнозных месяцев' : 'No forecast periods',
  readOnlyNote: russian ? 'Расчётные значения являются прогнозом, а не подтверждением платежей или фактической ликвидности.' : 'Calculated values are forecasts, not confirmation of payments or actual liquidity.',
  back: russian ? '← К прогнозу' : '← Back to forecast',
  monthDescription: russian ? 'Плановые поступления и платежи за месяц из того же серверного прогноза.' : 'Scheduled inflows and outflows for this month from the same server forecast.',
  items: russian ? 'События месяца' : 'Monthly events',
  noItems: russian ? 'Нет событий за этот месяц' : 'No events for this month',
  date: russian ? 'Дата' : 'Date',
  event: russian ? 'Операция' : 'Event',
  amount: russian ? 'Сумма, USD' : 'Amount, USD',
  positive: russian ? 'Поступление' : 'Inflow',
  negative: russian ? 'Отток' : 'Outflow',
  refresh: russian ? 'Обновить' : 'Refresh',
  invalidMonth: russian ? 'Неверный формат месяца.' : 'Invalid month format.',
};

const locale = russian ? 'ru-RU' : 'en-US';
const finiteMoney = (value: unknown) => typeof value === 'number' && Number.isFinite(value)
  ? new Intl.NumberFormat(locale, { style: 'currency', currency: 'USD', maximumFractionDigits: 2 }).format(value)
  : '—';
type CoverageState = 'shortfall' | 'covered' | 'unknown';
interface DecimalValue { coefficient: bigint; scale: number }
const decimalValue = (value: number): DecimalValue | null => {
  const match = /^(-?)(\d+)(?:\.(\d*))?(?:e([+-]?\d+))?$/i.exec(value.toString());
  if (!match) return null;
  const fraction = match[3] ?? '';
  const exponent = Number(match[4] ?? 0);
  if (!Number.isSafeInteger(exponent)) return null;
  let coefficient = BigInt(`${match[2]}${fraction}`);
  let scale = fraction.length - exponent;
  if (match[1] === '-') coefficient = -coefficient;
  if (scale < 0) {
    coefficient *= 10n ** BigInt(-scale);
    scale = 0;
  }
  while (scale > 0 && coefficient % 10n === 0n) {
    coefficient /= 10n;
    scale--;
  }
  return { coefficient, scale };
};
const coverageState = (period: CashFlowPeriod): CoverageState => {
  const { requiredOutflow, availableOnDate, shortfall } = period;
  if (typeof requiredOutflow !== 'number' || !Number.isFinite(requiredOutflow) || requiredOutflow < 0 ||
      typeof availableOnDate !== 'number' || !Number.isFinite(availableOnDate) ||
      typeof shortfall !== 'number' || !Number.isFinite(shortfall) || shortfall < 0) return 'unknown';
  const required = decimalValue(requiredOutflow);
  const available = decimalValue(availableOnDate);
  const reported = decimalValue(shortfall);
  if (!required || !available || !reported) return 'unknown';
  const scale = Math.max(required.scale, available.scale, reported.scale);
  const units = (value: DecimalValue) => value.coefficient * 10n ** BigInt(scale - value.scale);
  const expectedShortfall = units(required) - units(available);
  if ((expectedShortfall > 0n ? expectedShortfall : 0n) !== units(reported)) return 'unknown';
  return shortfall > 0 ? 'shortfall' : 'covered';
};
const monthKey = (value: unknown) => typeof value === 'string' ? value.slice(0, 7) : '';
const monthDate = (value: string) => {
  const match = /^(\d{4})-(\d{2})$/.exec(value);
  return match && Number(match[2]) >= 1 && Number(match[2]) <= 12
    ? new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, 1))
    : null;
};
const monthLabel = (value: unknown) => {
  const date = monthDate(monthKey(value));
  return date ? new Intl.DateTimeFormat(locale, { year: 'numeric', month: 'long', timeZone: 'UTC' }).format(date) : typeof value === 'string' ? value : '—';
};
const dateLabel = (value: string) => {
  const date = new Date(value);
  return Number.isFinite(date.getTime()) ? new Intl.DateTimeFormat(locale, { year: 'numeric', month: 'short', day: 'numeric', timeZone: 'UTC' }).format(date) : '—';
};
const eventDirections: Record<string, 'outflow' | 'inflow'> = {
  'Outflow:PaymentPlan': 'outflow',
  'Inflow:Rent': 'inflow',
  'Inflow:Sale': 'inflow',
  'Inflow:User': 'inflow',
};

function PeriodSummary({ period, compact = false }: { period: CashFlowPeriod; compact?: boolean }) {
  const state = coverageState(period);
  const status = state === 'shortfall' ? copy.shortfall : state === 'covered' ? copy.ok : copy.coverageUnknown;
  return <div className="admin-finance-summary">
    <Metric label={copy.required} value={finiteMoney(period.requiredOutflow)} />
    <Metric label={copy.available} value={finiteMoney(period.availableOnDate)} />
    <Metric label={copy.shortfall} value={state === 'shortfall' ? finiteMoney(period.shortfall) : state === 'covered' ? copy.ok : copy.coverageUnknown} />
    {compact && <span className="admin-finance-status" data-status={state}>{status}</span>}
  </div>;
}

function EventRows({ items }: { items: CashFlowItem[] }) {
  return <div className="admin-finance-events">
    {items.map((item, index) => {
      const amountIsValid = typeof item.amount === 'number' && Number.isFinite(item.amount);
      const kind = typeof item.kind === 'string' ? item.kind : '';
      const expectedDirection = Object.prototype.hasOwnProperty.call(eventDirections, kind)
        ? eventDirections[kind] : undefined;
      const direction = amountIsValid && expectedDirection &&
        (expectedDirection === 'outflow' ? item.amount < 0 : item.amount > 0)
        ? expectedDirection : 'unknown';
      const isOutflow = direction === 'outflow';
      const amountClass = direction === 'outflow' ? 'admin-finance-negative' : direction === 'inflow' ? 'admin-finance-positive' : undefined;
      return <article className="admin-finance-event" key={`${item.date}-${item.kind}-${index}`}>
        <time dateTime={item.date}>{dateLabel(item.date)}</time>
        <div><span className={`tag ${isOutflow ? 'status-warning' : ''}`}>{direction === 'outflow' ? copy.negative : direction === 'inflow' ? copy.positive : copy.eventUnknown}</span>
          <strong>{item.label || kind || '—'}</strong>
          {item.propertyId && <Link className="identifier" to={`/admin/properties/${encodeURIComponent(item.propertyId)}`}>{item.propertyTitle || item.propertyId}</Link>}
        </div>
        <strong className={amountClass}>{finiteMoney(item.amount)}</strong>
      </article>;
    })}
  </div>;
}

export function AdminFinanceForecast() {
  const resource = useResource<CashFlowForecast>('/admin/finance/forecast');
  return <>
    <Heading title={copy.forecast} description={copy.forecastDescription}>
      <button onClick={resource.retry}>{copy.refresh}</button>
    </Heading>
    <Resource resource={resource}>{data => <>
      <section className="metrics admin-metrics"><Metric label={copy.balance} value={finiteMoney(data.superUserBalance)} /></section>
      <p className="muted">{copy.balanceNote} {copy.readOnlyNote}</p>
      {!data.periods?.length ? <Empty title={copy.noPeriods} /> : <section className="admin-finance-periods" aria-label={copy.forecast}>
        {data.periods.map(period => {
          const ym = monthKey(period.period);
          const state = coverageState(period);
          const status = state === 'shortfall' ? `${copy.shortfall}: ${finiteMoney(period.shortfall)}` : state === 'covered' ? copy.ok : copy.coverageUnknown;
          return <article className={`panel admin-finance-period${state === 'shortfall' ? ' has-shortfall' : ''}`} key={period.period}>
            <header><h2>{monthLabel(period.period)}</h2><span className="admin-finance-status" data-status={state}>{status}</span></header>
            <PeriodSummary period={period} />
            <details><summary>{copy.detail} · {period.items?.length ?? 0}</summary>
              {period.items?.length ? <EventRows items={period.items} /> : <Empty title={copy.noItems} />}
            </details>
            {monthDate(ym) ? <Link className="button secondary" to={`/admin/finance/${encodeURIComponent(ym)}`}>{copy.openMonth} →</Link> : <span className="muted">{copy.invalidMonth}</span>}
          </article>;
        })}
      </section>}
    </>}</Resource>
  </>;
}

export function AdminFinanceMonth() {
  const { ym = '' } = useParams();
  const valid = monthDate(ym);
  if (!valid) return <>
    <Link to="/admin/finance">{copy.back}</Link>
    <Heading title={copy.invalidMonth} description={copy.monthDescription} />
    <div className="state" role="alert"><p>{copy.invalidMonth}</p></div>
  </>;
  return <ValidFinanceMonth ym={ym} />;
}

function ValidFinanceMonth({ ym }: { ym: string }) {
  const resource = useResource<CashFlowPeriod>(`/admin/finance/period/${encodeURIComponent(ym)}`);
  return <>
    <Link to="/admin/finance">{copy.back}</Link>
    <Heading title={monthLabel(ym)} description={copy.monthDescription}>
      <button onClick={resource.retry}>{copy.refresh}</button>
    </Heading>
    <Resource resource={resource}>{period => <>
      <section className="metrics admin-metrics"><Metric label={copy.required} value={finiteMoney(period.requiredOutflow)} /><Metric label={copy.available} value={finiteMoney(period.availableOnDate)} /><Metric label={copy.shortfall} value={coverageState(period) === 'shortfall' ? finiteMoney(period.shortfall) : coverageState(period) === 'covered' ? copy.ok : copy.coverageUnknown} /></section>
      <p className="muted">{copy.readOnlyNote}</p>
      <section className="panel admin-finance-month"><h2>{copy.items}</h2>
        {period.items?.length ? <EventRows items={period.items} /> : <Empty title={copy.noItems} />}
      </section>
    </>}</Resource>
  </>;
}
