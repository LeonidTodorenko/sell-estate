import React, { useEffect, useState } from 'react';
import { Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import api from '../api';
import AssetAllocation from './AssetAllocation';
import { ScenarioPlot, readScenario, type Scenario } from './AssistantScenarioCard';
import theme from '../constants/theme';

type Result = {
  demo: boolean; canApply: boolean; cost: number | null;
  additionalFunds?: number | null; remainingBalance?: number | null;
  concentration?: number | null; projectedConcentration?: number | null;
  current?: { propertyId: string; name: string; amount: number }[];
  projected?: { propertyId: string; name: string; amount: number }[] | null;
  forecast: Scenario['data'] | null; rateSource: string | null; ratesAsOf: string | null;
};
const usd = (n: number | null | undefined) => typeof n === 'number' && Number.isFinite(n)
  ? n.toLocaleString('en-US', { style: 'currency', currency: 'USD' }) : 'Unavailable';

export default function InvestmentPlanner({ propertyId, name, totalShares }: { propertyId: string; name: string; totalShares?: number }) {
  const [shares, setShares] = useState('1');
  const [year, setYear] = useState(5);
  const [initialized, setInitialized] = useState(false);
  const [risk, setRisk] = useState(false);
  const [advanced, setAdvanced] = useState(false);
  const [impact, setImpact] = useState(false);
  const [rates, setRates] = useState(['', '', '']);
  const [start, setStart] = useState('');
  const [fee, setFee] = useState('');
  const [assume, setAssume] = useState(true);
  const [attempt, setAttempt] = useState(0);
  const [result, setResult] = useState<{ key: string; data?: Result; error?: boolean }>();
  const [serverDefaults, setServerDefaults] = useState<Scenario['data']>();
  const count = Number(shares);
  const defaults = rates.every(v => !v.trim());
  const [negative, base, optimistic] = rates.map(v => v.trim() ? Number(v) : NaN);
  const valid = /^\d+$/.test(shares) && Number.isSafeInteger(count) && count > 0 && count <= (totalShares && totalShares > 0 ? totalShares : 2147483647) &&
    (defaults || ([negative, base, optimistic].every(v => Number.isFinite(v) && v >= -100 && v <= 100) &&
      negative < 0 && negative <= base && base <= optimistic)) &&
    (!start || /^\d{4}-\d{2}-\d{2}$/.test(start)) && (!fee || (Number(fee) >= 0 && Number(fee) <= 100));
  const key = JSON.stringify([propertyId, count, year, rates, start, fee, assume, attempt]);
  useEffect(() => {
    if (!valid) return;
    const controller = new AbortController();
    const timer = setTimeout(() => {
      void api.post<Result>('/investment-planner/' + encodeURIComponent(propertyId), {
        shares: count, horizon: year, assumePeriodStart: assume,
        growth: defaults ? null : { negative, base, optimistic },
        rent: { startDate: start || null, feePercent: fee ? Number(fee) : null },
      }, { signal: controller.signal, silentLoading: true, silentError: true } as any)
        .then(({ data }) => {
          if (controller.signal.aborted) return;
          setResult({ key, data });
          if (defaults && !start && !fee && assume && data.forecast) setServerDefaults(data.forecast);
          if (!initialized) {
            const owned = data.forecast?.ownedShares;
            if (typeof owned === 'number' && Number.isSafeInteger(owned) && owned > 0 && count === 1)
              setShares(String(owned));
            setInitialized(true);
          }
        }).catch(() => { if (!controller.signal.aborted) setResult({ key, error: true }); });
    }, 350);
    return () => { clearTimeout(timer); controller.abort(); };
  }, [key, valid, propertyId, count, year, assume, defaults, negative, base, optimistic, start, fee, initialized]);
  const data = result?.key === key ? result.data : undefined;
  const card = data?.forecast && readScenario({ property: name, horizon: year, demo: data.demo,
    source: data.rateSource, ratesAsOf: data.ratesAsOf, data: data.forecast });
  const f = card?.data;
  const scenario = (id: string) => f?.scenarios.find(s => s.id === id);
  const point = (id: string) => scenario(id)?.points.find(p => p.year === year);
  const rent = f?.rentalProjection?.points.find(p => p.year === year);
  const starting = scenario('base')?.points[0]?.positionValue;
  const reset = () => { setRates(['', '', '']); setStart(''); setFee(''); setAssume(true); };
  const toggle = (label: string, open: boolean, action: () => void) =>
    <Pressable accessibilityRole="button" accessibilityState={{ expanded: open }} onPress={action} style={styles.disclosure}>
      <Text style={styles.heading}>{label} {open ? '−' : '+'}</Text>
    </Pressable>;
  const metric = (label: string, value: string) => <View style={styles.metric}>
    <Text style={styles.label}>{label}</Text><Text style={styles.value}>{value}</Text></View>;
  const input = (label: string, value: string, change: (v: string) => void, placeholder: string, numeric = false) =>
    <View style={styles.field}><Text style={styles.label}>{label}</Text>
      <TextInput accessibilityLabel={label} style={styles.input} value={value} onChangeText={change}
        placeholder={placeholder} keyboardType={numeric ? 'numbers-and-punctuation' : 'default'} />
      <Text style={styles.label}>{value ? 'Your override' : 'Server default'} · {placeholder}</Text></View>;
  return <View style={styles.card}>
    <Text style={styles.heading}>{name}</Text>
    <Text style={styles.label}>Number of shares</Text>
    <View style={styles.row}>
      <Pressable accessibilityRole="button" accessibilityLabel="Remove one share" style={styles.button}
        onPress={() => setShares(String(Math.max(1, (Number.isSafeInteger(count) ? count : 1) - 1)))}><Text>−</Text></Pressable>
      <TextInput accessibilityLabel="Number of shares" style={[styles.input, styles.shareInput]} keyboardType="number-pad" value={shares} onChangeText={setShares}/>
      <Pressable accessibilityRole="button" accessibilityLabel="Add one share" style={styles.button}
        onPress={() => setShares(String(Math.min(totalShares && totalShares > 0 ? totalShares : 2147483647, (Number.isSafeInteger(count) ? count : 0) + 1)))}><Text>+</Text></Pressable>
    </View>
    <Text style={styles.label}>Investment period · {year} {year === 1 ? 'year' : 'years'}</Text>
    <View style={styles.row}>{[1, 3, 5, 10].map(n => <Pressable key={n} accessibilityRole="button"
      accessibilityState={{ selected: n === year }} style={[styles.button, n === year && styles.selected]}
      onPress={() => setYear(n)}><Text>{n} yr</Text></Pressable>)}</View>
    <View style={styles.row}>{Array.from({ length: 10 }, (_, i) => i + 1).map(n =>
      <Pressable key={n} accessibilityRole="button" accessibilityLabel={'Period ' + n + ' years'}
        accessibilityState={{ selected: n === year }} style={[styles.small, n === year && styles.selected]}
        onPress={() => setYear(n)}><Text>{n}</Text></Pressable>)}</View>
    {!valid && <Text style={styles.label}>Enter a positive whole share count and valid scenario settings.</Text>}
    {valid && !data && (result?.key === key && result.error
      ? <Pressable style={styles.button} onPress={() => setAttempt(n => n + 1)}><Text>Forecast unavailable · Retry</Text></Pressable>
      : <Text style={styles.label}>Calculating…</Text>)}
    {data && <>
      {!data.canApply && <Text style={styles.label}>New purchases are currently closed. You can still explore potential investment returns.</Text>}
      {metric('Starting value', usd(starting))}
      {metric('Potential value · Base', usd(point('base')?.positionValue))}
      {metric('Potential net rent · conditional', usd(rent?.afterClubFee))}
      <Text style={styles.label}>Prices can fall. Returns and rental payouts are uncertain.</Text>
      {f?.rentalStartSource === 'forecast-period-start' && <Text style={styles.label}>Rent is modeled conditionally from the forecast start.</Text>}
      {f ? <>
        <Text style={styles.heading}>Value of your share position</Text>
        <ScenarioPlot year={year} series={f.scenarios.filter(s => s.id !== 'negative')}/>
        {f.rentalProjection && <>
          <Text style={styles.heading}>Conditional rental income</Text>
          <ScenarioPlot year={year} labels={{ base: 'Before club fee', optimistic: 'After club fee' }}
            series={(['base', 'optimistic'] as const).map(id => ({ id, annualGrowthPercent: 0,
              points: f.rentalProjection!.points.map(p => ({ year: p.year, positionValue: id === 'base' ? p.beforeClubFee ?? null : p.afterClubFee })) }))}/>
        </>}
        {f.cashFlow?.some(p => p.scheduledStageOutflow != null && p.scheduledStageOutflow > 0) && <>
          <Text style={styles.heading}>Scheduled cash flow</Text>
          <ScenarioPlot year={year} labels={{ base: 'Scheduled outflow', optimistic: 'Net after scheduled stages' }}
            series={(['base', 'optimistic'] as const).map(id => ({ id, annualGrowthPercent: 0,
              points: f.cashFlow!.map(p => ({ year: p.year, positionValue: id === 'base' ? p.scheduledStageOutflow : p.netCashAfterScheduledStages })) }))}/>
        </>}
      </> : <Text style={styles.label}>Forecast unavailable without approved growth rates or complete valuation data.</Text>}
    </>}
    {toggle('Risks & assumptions', risk, () => setRisk(!risk))}
    {risk && <View style={styles.field}>
      <Text style={styles.label}>Prices can fall and returns are not guaranteed.</Text>
      {(['base', 'optimistic', 'negative'] as const).map(id => <Text key={id} style={styles.label}>
        {id === 'negative' ? 'Stress' : id === 'base' ? 'Base' : 'Optimistic'} annual growth · {scenario(id)?.annualGrowthPercent ?? 'Unavailable'}{scenario(id) ? '%' : ''}
      </Text>)}
      <Text style={styles.label}>Saved property valuation · {usd(f?.recordedPropertyPrice)}</Text>
      <Text style={styles.label}>Rental start · {f?.rentAssumptions?.startDate
        ? (f.rentalStartSource === 'confirmed' ? 'Confirmed · ' : 'Conditional · ') + f.rentAssumptions.startDate : 'Unknown'}</Text>
      <Text style={styles.label}>Current club fee · {serverDefaults?.currentRentalFeePercent ?? (serverDefaults?.rentalFeeSource === 'demo' ? serverDefaults.rentAssumptions?.feePercent : null) ?? 'Unavailable'}{serverDefaults?.currentRentalFeePercent != null || serverDefaults?.rentalFeeSource === 'demo' ? '%' : ''}</Text>
      <Text style={styles.label}>Assumptions · {data?.rateSource ?? 'Unavailable'} {data?.ratesAsOf ?? ''}</Text>
      <Text style={styles.label}>Stress value · {usd(point('negative')?.positionValue)}</Text>
      {f && <ScenarioPlot year={year} series={f.scenarios.filter(s => s.id === 'negative')}/>}
      <Text style={styles.label}>Cost if purchased · {usd(data?.cost)} · Offer per share · {usd(f?.offerPricePerShare)}</Text>
    </View>}
    {toggle('Advanced settings', advanced, () => setAdvanced(!advanced))}
    {advanced && <View style={styles.field}>
      <Text style={styles.label}>Local scenario overrides only. Blank fields use server defaults. Filled fields are your overrides.</Text>
      {['Stress growth (%)', 'Base growth (%)', 'Optimistic growth (%)'].map((label, i) =>
        <React.Fragment key={label}>{input(label, rates[i], v => setRates(old => old.map((r, j) => i === j ? v : r)),
          String(serverDefaults?.scenarios.find(s => s.id === ['negative', 'base', 'optimistic'][i])?.annualGrowthPercent ?? 'Unavailable'), true)}</React.Fragment>)}
      {input('Assumed rental start', start, setStart, serverDefaults?.rentAssumptions?.startDate ?? 'YYYY-MM-DD')}
      {input('Assumed club fee (%)', fee, setFee, String(serverDefaults?.currentRentalFeePercent ?? serverDefaults?.rentAssumptions?.feePercent ?? 'Unavailable'), true)}
      <Pressable style={styles.button} accessibilityRole="checkbox" accessibilityState={{ checked: assume }} onPress={() => setAssume(!assume)}>
        <Text>{assume ? '✓ ' : ''}Assume forecast start when rental date is unknown</Text></Pressable>
      <Pressable style={styles.button} accessibilityRole="button" onPress={reset}><Text>Reset to defaults</Text></Pressable>
      {data && <>
        {toggle('Portfolio impact', impact, () => setImpact(!impact))}
        {impact && <View style={styles.field}>
          <Text style={styles.label}>Additional funds needed · {usd(data.additionalFunds)}</Text>
          <Text style={styles.label}>Balance after modeled purchase · {usd(data.remainingBalance)}</Text>
          <Text style={styles.label}>Concentration by recorded cost · {data.concentration == null ? 'Unavailable' : data.concentration + '%'} → {data.projectedConcentration == null ? 'Unavailable' : data.projectedConcentration + '%'}</Text>
          {([['Current portfolio', data.current], ['After modeled purchase', data.projected]] as const).map(([label, positions]) =>
            <AssetAllocation key={label} title={label} description="Recorded cost in USD."
              items={(positions ?? []).map(p => ({ id: p.propertyId, label: p.name, value: p.amount }))}/>)}
        </View>}
      </>}
    </View>}
  </View>;
}

const styles = StyleSheet.create({
  card: { padding: 14, gap: 10, borderRadius: 16, backgroundColor: theme.colors.surface },
  heading: { fontSize: 17, fontWeight: '700', color: theme.colors.text },
  label: { color: theme.colors.textSecondary, fontSize: 14 },
  value: { color: theme.colors.text, fontSize: 21, fontWeight: '700' },
  metric: { gap: 3, paddingVertical: 4 },
  row: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, alignItems: 'center' },
  button: { minHeight: 44, minWidth: 44, padding: 10, justifyContent: 'center', alignItems: 'center', borderRadius: 8, backgroundColor: '#edf5ef' },
  small: { minWidth: 29, minHeight: 36, justifyContent: 'center', alignItems: 'center', borderRadius: 6, backgroundColor: '#edf5ef' },
  selected: { backgroundColor: '#c8e8d5' },
  input: { minHeight: 44, borderWidth: 1, borderColor: '#a8bbae', borderRadius: 8, paddingHorizontal: 10, color: theme.colors.text },
  shareInput: { width: 76, textAlign: 'center' },
  field: { gap: 6 },
  disclosure: { minHeight: 44, justifyContent: 'center', borderTopWidth: 1, borderColor: '#d4e2d9' },
});
