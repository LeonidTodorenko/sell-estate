import React, { useEffect, useState } from 'react';
import { Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import api from '../api';
import AssetAllocation, { type AllocationAmount } from './AssetAllocation';
import { AssistantScenarioCard, readScenario, type Scenario } from './AssistantScenarioCard';
import theme from '../constants/theme';

type Result = {
  demo: boolean; balance: number; availableShares: number; canApply: boolean; purchasableShares: number; cost: number | null;
  additionalFunds: number | null; remainingBalance: number | null;
  concentration: number | null; projectedConcentration: number | null;
  current: { propertyId: string; name: string; amount: number }[];
  projected: { propertyId: string; name: string; amount: number }[] | null;
  forecast: Scenario['data'] | null; rateSource: string | null; ratesAsOf: string | null;
};

export default function InvestmentPlanner({ propertyId, name }: { propertyId: string; name: string }) {
  const [open, setOpen] = useState(false);
  const [shares, setShares] = useState('1');
  const [year, setYear] = useState(5);
  const [custom, setCustom] = useState('');
  const [start, setStart] = useState('');
  const [fee, setFee] = useState('');
  const [result, setResult] = useState<{ key: string; data?: Result; error?: boolean }>();
  const count = Number(shares);
  const valid = /^\d+$/.test(shares) && Number.isSafeInteger(count) && count > 0 && count <= 2147483647 &&
    (!start || /^\d{4}-\d{2}-\d{2}$/.test(start)) && (!fee || (Number(fee) >= 0 && Number(fee) <= 100));
  const key = JSON.stringify([propertyId, shares, year, start, fee]);
  useEffect(() => {
    if (!open || !valid) return;
    const controller = new AbortController();
    const timer = setTimeout(() => {
      void api.post<Result>(`/investment-planner/${encodeURIComponent(propertyId)}`, {
        shares: count, horizon: year, rent: { startDate: start || null, feePercent: fee ? Number(fee) : null },
      }, { signal: controller.signal, silentLoading: true, silentError: true } as any)
        .then(response => { if (!controller.signal.aborted) setResult({ key, data: response.data }); })
        .catch(() => { if (!controller.signal.aborted) setResult({ key, error: true }); });
    }, 350);
    return () => { clearTimeout(timer); controller.abort(); };
  }, [open, valid, key, propertyId, count, year, start, fee]);
  const data = result?.key === key ? result.data : undefined;
  const scenario = data?.forecast && readScenario({ property: name, horizon: year, demo: data.demo,
    source: data.rateSource, ratesAsOf: data.ratesAsOf, data: data.forecast });
  const money = (n: number | null) => typeof n === 'number' && Number.isFinite(n)
    ? n.toLocaleString('en-US', { style: 'currency', currency: 'USD' }) : 'Unavailable';
  const rows = (positions: Result['current']): AllocationAmount[] => positions.map(p =>
    ({ id: p.propertyId, label: p.name, value: p.amount }));
  return <View style={styles.card}>
    <Pressable accessibilityRole="button" accessibilityState={{ expanded: open }} onPress={() => setOpen(!open)} style={styles.button}>
      <Text style={styles.heading}>Investment Planner</Text>
    </Pressable>
    {open && <>
      <Text style={styles.text}>Model a purchase of {name}. No transaction will be made.</Text>
      <Text style={styles.text}>Shares to model</Text>
      <TextInput accessibilityLabel="Shares to model" style={styles.input} keyboardType="number-pad" value={shares} onChangeText={setShares}/>
      <Text style={styles.text}>Forecast horizon · {year} years</Text>
      <View style={styles.row}>{[1, 3, 5, 10].map(n => <Pressable key={n} accessibilityRole="button"
        accessibilityState={{ selected: n === year }} style={[styles.button, n === year && styles.selected]}
        onPress={() => { setYear(n); setCustom(''); }}><Text style={styles.text}>{n} yr</Text></Pressable>)}</View>
      <TextInput accessibilityLabel="Custom horizon, 1 to 10 years" placeholder="Custom horizon (1–10)" style={styles.input}
        keyboardType="number-pad" value={custom} onChangeText={value => {
          setCustom(value); const n = Number(value); if (/^\d+$/.test(value) && n >= 1 && n <= 10) setYear(n);
        }}/>
      <Text style={styles.text}>Optional rental assumptions</Text>
      <TextInput accessibilityLabel="Assumed rental start date" placeholder="Start date YYYY-MM-DD" style={styles.input} value={start} onChangeText={setStart}/>
      <TextInput accessibilityLabel="Assumed club fee percentage" placeholder="Club fee (%)" style={styles.input} keyboardType="decimal-pad" value={fee} onChangeText={setFee}/>
      {!valid && <Text style={styles.text}>Enter a positive whole share count, a valid date format and a fee from 0 to 100.</Text>}
      {valid && !data && <Text style={styles.text}>{result?.key === key && result.error ? 'Forecast unavailable. Change an input to retry.' : 'Calculating…'}</Text>}
      {data && <>
        <Text style={styles.text}>{data.demo ? 'Demo · ' : ''}Available balance {money(data.balance)}</Text>
        <Text style={styles.text}>Unallocated shares {data.availableShares} · Available to purchase {data.purchasableShares}</Text>
        {!data.canApply && <Text style={styles.text}>This purchase is currently unavailable. Results are hypothetical only.</Text>}
        {count > data.purchasableShares && <Text style={styles.text}>Requested shares exceed current purchase availability.</Text>}
        <Text style={styles.text}>Purchase cost {money(data.cost)}</Text>
        <Text style={styles.text}>Additional funds needed {money(data.additionalFunds)}</Text>
        <Text style={styles.text}>Balance after purchase {money(data.remainingBalance)}</Text>
        <Text style={styles.text}>Property concentration by recorded cost · {data.concentration?.toFixed(1) ?? 'Unavailable'}% → {data.projectedConcentration?.toFixed(1) ?? 'Unavailable'}%</Text>
        <AssetAllocation title="Current portfolio" description="Recorded investment cost in USD." items={rows(data.current)}/>
        <AssetAllocation title="Portfolio after modeled purchase" description="Recorded cost plus the modeled purchase cost, in USD."
          items={data.projected ? rows(data.projected) : []}/>
        {scenario ? <AssistantScenarioCard key={key} card={scenario}/> :
          <Text style={styles.text}>Forecast unavailable without current approved growth rates or complete scenario data.</Text>}
        {scenario && <Text style={styles.text}>Rental projections are conditional. Supply a start date and fee to calculate after-fee income.</Text>}
      </>}
    </>}
  </View>;
}

const styles = StyleSheet.create({
  card: { padding: 14, gap: 8, borderRadius: 16, backgroundColor: theme.colors.surface },
  heading: { fontSize: 17, fontWeight: '700', color: theme.colors.text },
  text: { color: theme.colors.textSecondary },
  button: { minHeight: 44, paddingHorizontal: 10, justifyContent: 'center', borderRadius: 8 },
  selected: { backgroundColor: '#e7f4ed' },
  row: { flexDirection: 'row', flexWrap: 'wrap' },
  input: { borderWidth: 1, borderColor: '#b6c8bc', borderRadius: 8, padding: 10, color: theme.colors.text },
});
