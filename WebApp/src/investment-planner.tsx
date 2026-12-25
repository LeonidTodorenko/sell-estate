import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { api, ApiError, requestPlanner } from './api';
import { ForecastChart, forecastMoney } from './forecast-chart';
import { forecastRequest, horizons, initialInputs, isForecast, type Forecast, type Horizon, type Inputs } from './forecast-data';
import './investment-planner.css';

export function InvestmentPlanner({ propertyId, totalShares, isDemo = false }: {
  propertyId: string; totalShares: number; isDemo?: boolean;
}) {
  const title = useId();
  const [inputs, setInputs] = useState<Inputs>(() => ({ ...initialInputs, negative: '', base: '', optimistic: '' }));
  const [horizon, setHorizon] = useState<Horizon>(5);
  const [attempt, setAttempt] = useState(0);
  const [assume, setAssume] = useState(true);
  const [buybackOpen, setBuybackOpen] = useState(false);
  const initialized = useRef(false);
  const [defaults, setDefaults] = useState<Forecast>();
  const request = useMemo(() => forecastRequest(inputs, totalShares, horizon, true), [inputs, totalShares, horizon]);
  const [result, setResult] = useState<{ key: string; data?: Forecast; error?: string; source?: string; canApply?: boolean }>();
  const body = request.body;
  const key = JSON.stringify([propertyId, inputs, totalShares, horizon, attempt, assume]);
  const overrides = [inputs.negative, inputs.base, inputs.optimistic, inputs.startDate, inputs.feePercent, inputs.monthlyPropertyExpenses].some(v => !!v);
  useEffect(() => {
    if (!body) return;
    const controller = new AbortController();
    const timer = window.setTimeout(async () => {
      try {
        const response = await requestPlanner(propertyId, {
          shares: body.shares, horizon, growth: body.growth, rent: body.rent, assumePeriodStart: assume,
        }, controller.signal) as { forecast: unknown; rateSource: string | null; ratesAsOf: string | null; canApply?: boolean };
        if (controller.signal.aborted) return;
        const source = [response.rateSource, response.ratesAsOf].filter(Boolean).join(' · ');
        if (response.forecast === null) {
          setResult({ key, source, canApply: response.canApply, error: 'Approved growth rates are unavailable. You can explore a local scenario in Advanced settings.' });
          return;
        }
        if (!isForecast(response.forecast, propertyId, body.shares, body.horizons)) throw new Error('The server returned an unsupported forecast.');
        const data = response.forecast;
        if (!overrides && assume) setDefaults(data);
        setResult({ key, data, source, canApply: response.canApply });
        if (!initialized.current) {
          initialized.current = true;
          const owned = data.ownedShares;
          if (typeof owned === 'number' && Number.isSafeInteger(owned) && owned > 0 && inputs.shares === '1')
            setInputs(previous => ({ ...previous, shares: String(owned) }));
        }
      } catch (error) {
        if (controller.signal.aborted) return;
        const message = error instanceof ApiError && [404, 405].includes(error.status)
          ? 'The investment forecast is unavailable for this property.'
          : error instanceof Error ? error.message : 'The forecast could not be loaded.';
        setResult({ key, error: message });
      }
    }, 350);
    return () => { clearTimeout(timer); controller.abort(); };
  }, [body, key, propertyId, horizon, assume, overrides, inputs.shares]);
  const current = result?.key === key ? result : undefined;
  const data = current?.data;
  const edit = (name: keyof Inputs, value: string) => setInputs(previous => ({ ...previous, [name]: value }));
  const reset = () => { setInputs(previous => ({ ...initialInputs, shares: previous.shares, negative: '', base: '', optimistic: '' })); setAssume(true); };
  const step = (delta: number) => {
    const n = Number(inputs.shares);
    edit('shares', String(Math.max(1, Math.min(totalShares > 0 ? totalShares : 2147483647, (Number.isSafeInteger(n) ? n : 1) + delta))));
  };
  const field = (name: keyof Inputs, label: string, value: string, type = 'number') =>
    <label className="planner-field">{label}<input type={type} step={type === 'number' ? 'any' : undefined}
      pattern={type === 'text' ? '\\d{4}-\\d{2}-\\d{2}' : undefined}
      value={inputs[name]} placeholder={value} onChange={e => edit(name, e.target.value)}/>
      <small>{inputs[name] ? 'Your override' : 'Server default'} · {value}</small></label>;
  const rate = (id: string) => {
    const v = defaults?.scenarios.find(s => s.id === id)?.annualGrowthPercent;
    return v == null ? 'Unavailable' : v + '%';
  };
  const fee = defaults?.currentRentalFeePercent ?? (defaults?.rentalFeeSource === 'demo' ? defaults.rentAssumptions?.feePercent : null);
  const stress = data?.scenarios.find(s => s.id === 'negative')?.points.find(p => p.year === horizon);
  return <section className="panel investment-planner" aria-labelledby={title}>
    <header className="planner-heading"><div><h2 id={title}>Investment Planner</h2><p>Explore potential value and rental income.</p></div>
      {isDemo && <span className="tag">Demo</span>}</header>
    <div className="planner-controls">
      <div><label htmlFor={title + '-shares'}>Number of shares</label>
        <div className="planner-stepper">
          <button type="button" aria-label="Remove one share" disabled={Number(inputs.shares) <= 1} onClick={() => step(-1)}>−</button>
          <input id={title + '-shares'} type="number" min="1" max={totalShares > 0 ? totalShares : undefined} step="1" value={inputs.shares} onChange={e => edit('shares', e.target.value)}/>
          <button type="button" aria-label="Add one share" disabled={totalShares > 0 && Number(inputs.shares) >= totalShares} onClick={() => step(1)}>+</button>
        </div></div>
      <div><label htmlFor={title + '-period'}>Investment period</label>
        <div className="planner-period"><div className="chart-ranges" role="group" aria-label="Quick periods">
          {horizons.map(year => <button type="button" key={year} aria-pressed={horizon === year} onClick={() => setHorizon(year)}>{year} {year === 1 ? 'year' : 'years'}</button>)}
        </div><select id={title + '-period'} value={horizon} onChange={e => setHorizon(Number(e.target.value))}>
          {Array.from({ length: 10 }, (_, i) => i + 1).map(year => <option key={year} value={year}>{year} {year === 1 ? 'year' : 'years'}</option>)}
        </select></div></div>
    </div>
    {current?.canApply === false && <p className="planner-note">New purchases are currently closed. You can still explore potential investment returns.</p>}
    {request.error && <p role="status" className="planner-note">{request.error}</p>}
    {body && !current && <p role="status" className="planner-note">Calculating scenarios…</p>}
    {current?.error && <div role="alert" className="planner-note">{current.error} <button type="button" onClick={() => setAttempt(n => n + 1)}>Retry forecast</button></div>}
    {data && <ForecastResults data={data} horizon={horizon}/>}
    <details className="planner-disclosure"><summary>Risks &amp; assumptions</summary>
      <p>Prices can fall. Returns and rental payouts are uncertain.</p>
      <dl className="planner-facts">
        <div><dt>Base annual growth</dt><dd>{data ? data.scenarios.find(s => s.id === 'base')?.annualGrowthPercent + '%' : rate('base')}</dd></div>
        <div><dt>Optimistic annual growth</dt><dd>{data ? data.scenarios.find(s => s.id === 'optimistic')?.annualGrowthPercent + '%' : rate('optimistic')}</dd></div>
        <div><dt>Stress annual growth</dt><dd>{data ? data.scenarios.find(s => s.id === 'negative')?.annualGrowthPercent + '%' : rate('negative')}</dd></div>
        <div><dt>Saved property valuation</dt><dd>{forecastMoney(data?.recordedPropertyPrice ?? null)}</dd></div>
        <div><dt>Rental start</dt><dd>{data?.rentalStartSource === 'confirmed' ? 'Confirmed · ' + data.rentAssumptions?.startDate : data?.rentalStartSource === 'forecast-period-start' ? 'Conditional from forecast start' : data?.rentAssumptions?.startDate ? 'Assumed · ' + data.rentAssumptions.startDate : 'Unknown'}</dd></div>
        <div><dt>Current club fee</dt><dd>{fee == null ? 'Unavailable' : fee + '%'}</dd></div>
        <div><dt>Assumptions source</dt><dd>{current?.source || 'Unavailable'}</dd></div>
        <div><dt>Stress value at year {horizon}</dt><dd>{forecastMoney(stress?.positionValue ?? null)}</dd></div>
        <div><dt>Cost if purchased</dt><dd>{forecastMoney(data?.primaryPurchaseCost ?? null)}</dd></div>
        <div><dt>Offer price per share</dt><dd>{forecastMoney(data?.offerPricePerShare ?? null)}</dd></div>
      </dl>
      {data && <StressScenario data={data} horizon={horizon}/>}
    </details>
    <details className="planner-disclosure"><summary>Advanced settings {overrides || !assume ? '· Custom scenario' : ''}</summary>
      <p>Overrides apply to this local scenario only. Leave fields blank to use server defaults.</p>
      <div className="forecast-inputs">
        {field('negative', 'Stress growth (%)', rate('negative'))}
        {field('base', 'Base growth (%)', rate('base'))}
        {field('optimistic', 'Optimistic growth (%)', rate('optimistic'))}
        {field('startDate', 'Assumed rental start (YYYY-MM-DD)', defaults?.rentAssumptions?.startDate ?? 'Unavailable', 'text')}
        {field('feePercent', 'Assumed club fee (%)', fee == null ? 'Unavailable' : fee + '%')}
      </div>
      <label className="planner-checkbox"><input type="checkbox" checked={assume} onChange={e => setAssume(e.target.checked)}/> Assume rent starts at forecast start when no confirmed date is available</label>
      <button type="button" onClick={reset}>Reset to defaults</button>
      <details className="planner-disclosure" onToggle={e => setBuybackOpen(e.currentTarget.open)}>
        <summary>Platform buyback</summary>{buybackOpen && <Buyback propertyId={propertyId}/>}
      </details>
    </details>
  </section>;
}

function StressScenario({ data, horizon }: { data: Forecast; horizon: Horizon }) {
  const stress = data.scenarios.find(s => s.id === 'negative')!;
  return <section><h3>Stress scenario · {stress.annualGrowthPercent}% per year</h3>
    <div className="table-wrap" tabIndex={0} role="region" aria-label="Stress scenario data table"><table><thead><tr><th scope="col">Date</th><th scope="col">Position value (USD)</th></tr></thead>
      <tbody>{stress.points.filter(p => p.year <= horizon).map(p => <tr key={p.year}><th scope="row">{p.date}</th><td>{forecastMoney(p.positionValue)}</td></tr>)}</tbody></table></div>
  </section>;
}

export function ForecastResults({ data, horizon }: { data: Forecast; horizon: Horizon }) {
  const points = data.cashFlow.filter(p => p.year <= horizon);
  const base = data.scenarios.find(s => s.id === 'base')!;
  const optimistic = data.scenarios.find(s => s.id === 'optimistic')!;
  const start = base.points[0];
  const end = base.points.find(p => p.year === horizon)!;
  const valueSeries = [base, optimistic].map((scenario, i) => ({
    label: (i === 0 ? 'Base' : 'Optimistic') + ' (' + scenario.annualGrowthPercent + '%/yr)',
    color: i === 0 ? '#087a4e' : '#305f9f', dashed: i === 1,
    values: scenario.points.filter(p => p.year <= horizon).map(p => p.positionValue),
  }));
  const rentalPoints = data.rentalProjection?.points.filter(p => p.year <= horizon);
  const rent = rentalPoints?.at(-1)?.afterClubFee ?? null;
  return <>
    <dl className="forecast-totals">
      <div><dt>Starting value</dt><dd>{forecastMoney(start.positionValue)}</dd></div>
      <div><dt>Potential value · Base</dt><dd>{forecastMoney(end.positionValue)}</dd></div>
      <div><dt>Potential net rent · Conditional</dt><dd>{forecastMoney(rent)}</dd></div>
    </dl>
    <p className="planner-note">Prices can fall. Returns and rental payouts are uncertain. {data.rentalStartSource === 'forecast-period-start' && 'Rent is modeled conditionally from the forecast start.'}</p>
    <ForecastChart key={'value-' + horizon} title="Value of your share position" points={points} series={valueSeries}
      description="Illustrative value based on the saved property valuation."/>
    {rentalPoints && <ForecastChart key={'rent-' + horizon} title="Conditional rental income" points={rentalPoints}
      description="Cumulative modeled income for these shares. Rental payouts are uncertain."
      series={[
        { label: 'Before club fee', color: '#087a4e', values: rentalPoints.map(p => p.beforeClubFee) },
        { label: 'After club fee', color: '#305f9f', dashed: true, values: rentalPoints.map(p => p.afterClubFee) },
      ]}/>}
    {points.some(p => p.scheduledStageOutflow != null && p.scheduledStageOutflow > 0) &&
      <ForecastChart key={'cash-' + horizon} title="Scheduled cash flow" points={points}
        description="Modeled scheduled outflows and net cash after scheduled stages, when available."
        series={[
          { label: 'Scheduled outflow', color: '#a96824', values: points.map(p => p.scheduledStageOutflow) },
          { label: 'Net after scheduled stages', color: '#305f9f', dashed: true, values: points.map(p => p.netCashAfterScheduledStages) },
        ]}/>}
  </>;
}

export function RentalInputsSummary({ data, russian = false }: { data: Forecast; russian?: boolean }) {
  const label = (en: string, ru: string) => russian ? ru : en;
  const start = data.rentAssumptions?.startDate;
  const fee = data.rentAssumptions?.feePercent;
  const holding = data.ownedShares == null ? null : <p className="chart-note">
    {label('Currently owned', 'В собственности')}: {data.ownedShares} · {
      data.shares > data.ownedShares ? label('Hypothetical position', 'Гипотетическая позиция')
        : label('Within current holdings', 'В пределах текущих долей')}
  </p>;
  if (!data.rentAssumptions) return holding;
  const startLabel = data.rentalStartSource === 'confirmed' ? label('Confirmed rental start', 'Подтверждённое начало аренды')
    : data.rentalStartSource === 'forecast-period-start' ? label('Conditional rent from forecast start', 'Условная аренда с начала прогноза')
    : label('Assumed rental start', 'Предполагаемое начало аренды');
  const feeLabel = data.rentalFeeSource === 'current' ? label('Current rental fee', 'Текущая комиссия за аренду')
    : data.rentalFeeSource === 'demo' ? label('Demo rental fee', 'Комиссия Demo за аренду')
    : label('Scenario rental fee', 'Сценарная комиссия за аренду');
  return <>{holding}<p className="chart-note">
    {start ? startLabel + ' · ' + start : label('Rental start unknown', 'Начало аренды неизвестно')} · {
      fee == null ? label('Rental fee unavailable', 'Комиссия неизвестна') : feeLabel + ' · ' + fee + '%'}
    {data.rentalFeeSource === 'manual' && data.currentRentalFeePercent != null &&
      ' · ' + label('Current rental fee', 'Текущая комиссия за аренду') + ' · ' + data.currentRentalFeePercent + '%'}
  </p></>;
}

function Buyback({ propertyId }: { propertyId: string }) {
  const [price, setPrice] = useState<number | null>();
  useEffect(() => {
    const controller = new AbortController();
    api<{ buybackPrice: number | null }>(`/properties/${encodeURIComponent(propertyId)}/buyback-price`, controller.signal)
      .then(result => {
        if (!controller.signal.aborted) {
          const value = result?.buybackPrice;
          setPrice(typeof value === 'number' && Number.isFinite(value) && value > 0 ? value : null);
        }
      })
      .catch(() => { if (!controller.signal.aborted) setPrice(null); });
    return () => controller.abort();
  }, [propertyId]);

  return <section className="forecast-buyback">
    <h3>Platform buyback</h3>
    {typeof price === 'number' && <p><strong>{forecastMoney(price)}</strong> per share · saved buyback price</p>}
    {price === undefined && <p role="status">Checking the saved buyback price…</p>}
    {price === null && <p>Saved buyback price unavailable.</p>}
    <p>Availability is conditional. Platform buyback is unavailable in this WebApp release.</p>
  </section>;
}
