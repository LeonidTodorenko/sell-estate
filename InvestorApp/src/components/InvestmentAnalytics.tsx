import React, { useContext, useState } from 'react';
import { Pressable, StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import { useQuery } from '@tanstack/react-query';
import { LineChart } from 'react-native-chart-kit';
import api from '../api';
import { AuthContext } from '../contexts/AuthContext';
import { parseJwt } from '../services/auth';
import { jwtOwner } from '../services/purchaseIntentCore';
import AssetAllocation from './AssetAllocation';
import theme from '../constants/theme';

type Position = { propertyId: string; title: string; shares: number | null; listedShares: number | null; value: number | null; listedValue: number | null };
type Portfolio = { demo: boolean; propertyCount: number; total: number | null; listedValue: number | null; largest: Position | null; largestPercent: number | null; positions: Position[] };
type Period = { trades: number; shares: number | null; volume: number | null };
type Market = { demo: boolean; activeListings: number; listedShares: number | null; items: {
  propertyId: string; title: string; activeListings: number; listedShares: number | null;
  minOfferPrice: number | null; maxOfferPrice: number | null; averageOfferPrice: number | null;
  last30: Period; last90: Period; history: { date: string; price: number | null }[];
}[] };
const usd = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
const amount = (value: number | null) => typeof value === 'number' && Number.isFinite(value) ? usd.format(value) : 'Unavailable';
const quantity = (value: number | null) => typeof value === 'number' && Number.isFinite(value) ? value.toLocaleString('en-US') : 'Unavailable';

function useAnalytics<T extends { demo: boolean }>(kind: 'portfolio' | 'marketplace') {
  const { session } = useContext(AuthContext);
  const claims = parseJwt(session?.accessToken);
  let owner: string | undefined;
  try { owner = jwtOwner(claims, true); } catch { /* Signed-out accounts have no analytics. */ }
  const demo = claims?.isDemo === true || claims?.isDemo === 'true';
  const query = useQuery({
    queryKey: kind === 'portfolio' ? ['investments', 'aggregated', owner, 'analytics', demo]
      : ['marketplace', 'active', 'analytics', owner, demo],
    queryFn: async ({ signal }) => {
      const { data } = await api.get<T>('/analytics/' + kind, {
        signal, ...{ silentLoading: true, silentError: true, investmentOwner: owner, investmentDemo: demo },
      });
      if (data?.demo !== demo || !Array.isArray(kind === 'portfolio'
        ? (data as unknown as Portfolio).positions : (data as unknown as Market).items)) throw new Error('Unexpected analytics response');
      return data;
    },
    enabled: !!owner, retry: false, staleTime: 0,
  });
  return { ...query, authenticated: !!owner };
}

function Metric({ label, value }: { label: string; value: string }) {
  return <View style={styles.row}><Text style={styles.text}>{label}</Text><Text style={styles.value}>{value}</Text></View>;
}
function Action({ label, onPress }: { label: string; onPress: () => void }) {
  return <Pressable accessibilityRole="button" style={styles.button} onPress={onPress}><Text style={styles.value}>{label}</Text></Pressable>;
}

export function PortfolioAnalytics() {
  const result = useAnalytics<Portfolio>('portfolio');
  const data = result.data;
  return <View style={styles.panel}>
    <Text accessibilityRole="header" style={styles.heading}>Portfolio analytics</Text>
    {!result.authenticated ? <Text style={styles.text}>Sign in to view portfolio analytics.</Text>
      : result.isError ? <Action label="Analytics unavailable · Retry" onPress={() => void result.refetch()}/>
      : !data ? <Text style={styles.text}>Loading analytics…</Text> : <>
        {data.demo && <Text style={styles.heading}>Demo</Text>}
        <Text style={styles.text}>Account asset valuation: catalog share price × confirmed and listed shares. Wallet and pending reserves are excluded. Listed shares include positions still locked pending release.</Text>
        <Metric label="Properties" value={quantity(data.propertyCount)}/>
        <Metric label="Total property capital" value={amount(data.total)}/>
        <Metric label="Listed property capital" value={amount(data.listedValue)}/>
        <Metric label="Largest position · share of property capital" value={data.largest && data.largestPercent != null
          ? data.largest.title + ' · ' + data.largestPercent.toLocaleString('en-US', { maximumFractionDigits: 1 }) + '%' : 'Unavailable'}/>
        {data.total != null && data.total > 0 && data.positions.every(p => p.value != null)
          ? <AssetAllocation title="Portfolio by property" description="Percentage of total confirmed and listed property capital in USD."
            items={data.positions.map(p => ({ id: p.propertyId, label: p.title, value: p.value! }))}/>
          : <Text style={styles.text}>{data.positions.length ? 'Portfolio allocation unavailable.' : 'No property positions yet.'}</Text>}
        {data.positions.map(p => <View key={p.propertyId} style={styles.position}>
          <Text style={styles.heading}>{p.title}</Text>
          <Metric label="Total shares" value={quantity(p.shares)}/><Metric label="Listed shares" value={quantity(p.listedShares)}/>
          <Metric label="Property value" value={amount(p.value)}/><Metric label="Listed value" value={amount(p.listedValue)}/>
        </View>)}
        <Action label="Refresh analytics" onPress={() => void result.refetch()}/>
      </>}
  </View>;
}

export function MarketplaceAnalytics() {
  const result = useAnalytics<Market>('marketplace');
  const [propertyId, setPropertyId] = useState('');
  const [choosing, setChoosing] = useState(false);
  const { width } = useWindowDimensions();
  const data = result.data;
  const selected = data?.items.find(p => p.propertyId === propertyId) ?? data?.items[0];
  const history = selected?.history ?? [];
  return <View style={styles.panel}>
    <Text accessibilityRole="header" style={styles.heading}>Marketplace analytics</Text>
    {!result.authenticated ? <Text style={styles.text}>Sign in to view marketplace analytics.</Text>
      : result.isError ? <Action label="Analytics unavailable · Retry" onPress={() => void result.refetch()}/>
      : !data ? <Text style={styles.text}>Loading analytics…</Text> : <>
        {data.demo && <Text style={styles.heading}>Demo</Text>}
        <Metric label="All properties · Active listings" value={quantity(data.activeListings)}/>
        <Metric label="All properties · Listed shares" value={quantity(data.listedShares)}/>
        {!selected ? <Text style={styles.text}>No properties available for analytics.</Text> : <>
          <Action label={'Property · ' + selected.title} onPress={() => setChoosing(!choosing)}/>
          {choosing && data.items.map(p => <Action key={p.propertyId} label={p.title} onPress={() => {
            setPropertyId(p.propertyId); setChoosing(false);
          }}/>)}
          <Text style={styles.heading}>Active listings · starting offer prices</Text>
          <Metric label="Active listings" value={quantity(selected.activeListings)}/>
          <Metric label="Listed shares" value={quantity(selected.listedShares)}/>
          <Metric label="Minimum offer price / share" value={amount(selected.minOfferPrice)}/>
          <Metric label="Maximum offer price / share" value={amount(selected.maxOfferPrice)}/>
          <Metric label="Weighted average offer price / share" value={amount(selected.averageOfferPrice)}/>
          <Text style={styles.text}>Starting offers are weighted by listed shares. Marketplace prices are separate from property valuations.</Text>
          {([[30, selected.last30], [90, selected.last90]] as const).map(([days, period]) => <View key={days} style={styles.position}>
            <Text style={styles.heading}>Completed trades · Last {days} days</Text>
            <Metric label="Trades" value={quantity(period.trades)}/><Metric label="Shares sold" value={quantity(period.shares)}/>
            <Metric label="Gross volume (USD)" value={amount(period.volume)}/>
          </View>)}
          <Text style={styles.heading}>Completed sale price per share</Text>
          <Text style={styles.text}>Daily share-weighted actual USD sale prices. Only days with completed trades are shown.</Text>
          {history.length > 0 && history.every(p => p.price != null) ? <>
            {history.length > 1 && <LineChart width={Math.max(180, width - 64)} height={180}
              data={{ labels: history.map((p, i) => i === 0 || i === history.length - 1 ? p.date.slice(5) : ''),
                datasets: [{ data: history.map(p => p.price!) }] }} yAxisLabel="$" yAxisSuffix=""
              chartConfig={{ backgroundGradientFrom: '#fff', backgroundGradientTo: '#fff',
                color: opacity => 'rgba(8,122,78,' + opacity + ')', decimalPlaces: 2 }}
              withDots={history.length <= 10} fromZero/>}
            {history.map(p => <Metric key={p.date} label={p.date} value={amount(p.price)}/>)}
          </> : <Text style={styles.text}>{history.length ? 'Actual price history is incomplete.' : 'No completed sale price history in the last 90 days.'}</Text>}
        </>}
        <Action label="Refresh analytics" onPress={() => void result.refetch()}/>
      </>}
  </View>;
}

const styles = StyleSheet.create({
  panel: { padding: 12, borderWidth: 1, borderColor: theme.colors.border, backgroundColor: theme.colors.surface, borderRadius: 12, gap: 8, marginBottom: 12 },
  heading: { fontSize: 16, color: theme.colors.text, fontWeight: '700' },
  row: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, justifyContent: 'space-between' },
  text: { color: theme.colors.textSecondary, flexShrink: 1 },
  value: { color: theme.colors.text, fontWeight: '600', flexShrink: 1 },
  button: { minHeight: 44, justifyContent: 'center', backgroundColor: '#f2f7f3', borderRadius: 8, padding: 8 },
  position: { borderTopWidth: 1, borderColor: theme.colors.border, paddingTop: 8, gap: 6 },
});
