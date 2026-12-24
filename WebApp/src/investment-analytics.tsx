import { useState } from 'react';
import { AllocationChart, HistoryChart } from './charts';
import { money } from './format';
import { Resource, useResource } from './ui';

type Position = { propertyId: string; title: string; shares: number | null; listedShares: number | null; value: number | null; listedValue: number | null };
type Portfolio = { demo: boolean; propertyCount: number; total: number | null; listedValue: number | null; largest: Position | null; largestPercent: number | null; positions: Position[] };
type Period = { trades: number; shares: number | null; volume: number | null };
type Market = { demo: boolean; asOf: string; activeListings: number; listedShares: number | null; items: {
  propertyId: string; title: string; activeListings: number; listedShares: number | null;
  minOfferPrice: number | null; maxOfferPrice: number | null; averageOfferPrice: number | null;
  last30: Period; last90: Period; history: { date: string; price: number | null }[];
}[] };
const quantity = (value: number | null) => typeof value !== 'number' || !Number.isFinite(value) ? 'Unavailable' : value.toLocaleString('en-US');
const amount = (value: number | null) => value == null ? 'Unavailable' : money(value);

export function PortfolioAnalytics() {
  const resource = useResource<Portfolio>('/analytics/portfolio');
  return <section className="panel" aria-label="Portfolio analytics">
    <div className="section-heading"><h2>Portfolio analytics</h2><button onClick={resource.retry}>Refresh analytics</button></div>
    <Resource resource={resource}>{data => !Array.isArray(data?.positions) ? <p role="alert">Portfolio analytics unavailable.</p> : <>
      <p>Property capital uses the account asset valuation: catalog share price × confirmed and listed shares. Wallet and pending reserves are excluded. Listed shares include positions still locked pending release.</p>
      {data.demo && <span className="tag">Demo</span>}
      <dl><dt>Properties</dt><dd>{quantity(data.propertyCount)}</dd>
        <dt>Total property capital</dt><dd>{amount(data.total)}</dd><dt>Listed property capital</dt><dd>{amount(data.listedValue)}</dd>
        <dt>Largest position · share of property capital</dt><dd>{data.largest && data.largestPercent != null
          ? data.largest.title + ' · ' + data.largestPercent.toLocaleString('en-US', { maximumFractionDigits: 1 }) + '%' : 'Unavailable'}</dd></dl>
      {data.total != null && data.total > 0 && data.positions.every(p => p.value != null)
        ? <AllocationChart title="Portfolio by property" description="Percentage of total confirmed and listed property capital in USD."
          items={data.positions.map(p => ({ label: p.title, value: p.value! }))}/>
        : <p role="status">{data.positions.length ? 'Portfolio allocation unavailable.' : 'No property positions yet.'}</p>}
      {data.positions.length > 0 && <div className="table-wrap"><table><thead><tr><th>Property</th><th>Shares</th><th>Listed shares</th><th>Property value</th><th>Listed value</th></tr></thead>
        <tbody>{data.positions.map(p => <tr key={p.propertyId}><th>{p.title}</th><td>{quantity(p.shares)}</td><td>{quantity(p.listedShares)}</td><td>{amount(p.value)}</td><td>{amount(p.listedValue)}</td></tr>)}</tbody></table></div>}
    </>}</Resource></section>;
}

export function MarketplaceAnalytics() {
  const resource = useResource<Market>('/analytics/marketplace');
  const [propertyId, setPropertyId] = useState('');
  return <section className="panel" aria-label="Marketplace analytics">
    <div className="section-heading"><h2>Marketplace analytics</h2><button onClick={resource.retry}>Refresh analytics</button></div>
    <Resource resource={resource}>{data => {
      if (!Array.isArray(data?.items)) return <p role="alert">Marketplace analytics unavailable.</p>;
      const selected = data.items.find(p => p.propertyId === propertyId) ?? data.items[0];
      return <>{data.demo && <span className="tag">Demo</span>}
        <p>All properties · {quantity(data.activeListings)} active listings · {quantity(data.listedShares)} listed shares</p>
        {!selected ? <p>No properties available for analytics.</p> : <>
          <label>Property<select aria-label="Property for analytics" value={selected.propertyId} onChange={e => setPropertyId(e.target.value)}>
            {data.items.map(p => <option key={p.propertyId} value={p.propertyId}>{p.title}</option>)}</select></label>
          <h3>Active listings · starting offer prices</h3><dl>
            <dt>Active listings</dt><dd>{quantity(selected.activeListings)}</dd><dt>Listed shares</dt><dd>{quantity(selected.listedShares)}</dd>
            <dt>Minimum offer price / share</dt><dd>{amount(selected.minOfferPrice)}</dd>
            <dt>Maximum offer price / share</dt><dd>{amount(selected.maxOfferPrice)}</dd>
            <dt>Weighted average offer price / share</dt><dd>{amount(selected.averageOfferPrice)}</dd></dl>
          <p>Prices are starting offers weighted by listed shares. Marketplace prices are separate from property valuations.</p>
          <h3>Completed marketplace trades</h3>
          <div className="table-wrap"><table><thead><tr><th>Period</th><th>Trades</th><th>Shares sold</th><th>Gross volume (USD)</th></tr></thead>
            <tbody>{([[30, selected.last30], [90, selected.last90]] as const).map(([days, p]) => <tr key={days}><th>Last {days} days</th><td>{quantity(p.trades)}</td><td>{quantity(p.shares)}</td><td>{amount(p.volume)}</td></tr>)}</tbody></table></div>
          {selected.history.length > 0 && selected.history.every(p => p.price != null)
            ? <HistoryChart key={selected.propertyId} title="Completed sale price per share" points={selected.history.map(p => ({ date: p.date, total: p.price! }))}
                description="Daily share-weighted actual sale prices in USD over the last 90 days." historyNote="Only days with completed trades are shown."/>
            : <p role="status">{selected.history.length ? 'Actual price history is incomplete.' : 'No completed sale price history in the last 90 days.'}</p>}
        </>}</>;
    }}</Resource></section>;
}
