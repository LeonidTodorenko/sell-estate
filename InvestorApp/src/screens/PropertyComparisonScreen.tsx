import React, { useContext, useEffect, useState } from 'react';
import { Image, Pressable, ScrollView, StyleSheet, Switch, Text, TextInput, View } from 'react-native';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import api from '../api';
import { AuthContext } from '../contexts/AuthContext';
import theme from '../constants/theme';
import { parseJwt } from '../services/auth';
import { jwtOwner } from '../services/purchaseIntentCore';
import type { RootStackParamList } from '../navigation/AppNavigator';
import { ComparisonLines, ComparisonBars, comparisonColors, comparisonMoney, rentalAmounts, type ComparedProperty } from '../components/PropertyComparisonCharts';

type Props = NativeStackScreenProps<RootStackParamList, 'PropertyComparison'>;
type CatalogProperty = { id: string; title: string; totalShares: number; status: string; imageBase64?: string };
type Comparison = { shares: number; demo: boolean; items: [ComparedProperty, ComparedProperty] };
const silent = { silentLoading: true, silentError: true };

export default function PropertyComparisonScreen({ route, navigation }: Props) {
  const { session } = useContext(AuthContext);
  const claims = parseJwt(session?.accessToken);
  let owner: string | undefined;
  try { owner = jwtOwner(claims, true); } catch { /* No authenticated comparison account. */ }
  const demo = claims?.isDemo === true || claims?.isDemo === 'true';
  if (!session?.accessToken || !owner) return <View style={styles.content}>
    <Control label="Sign in to compare properties" onPress={() => navigation.navigate('Login')}/>
  </View>;
  return <ComparisonScreen key={session.accessToken + JSON.stringify(route.params)} initial={route.params}
    owner={owner} demo={demo}/>;
}

function ComparisonScreen({ initial, owner, demo }: { initial: Props['route']['params']; owner: string; demo: boolean }) {
  const scope = { ...silent, investmentOwner: owner, investmentDemo: demo };
  const [first, setFirst] = useState(initial?.first);
  const [second, setSecond] = useState(initial?.second);
  const [catalog, setCatalog] = useState<CatalogProperty[]>();
  const [catalogError, setCatalogError] = useState(false);
  const [retryCatalog, setRetryCatalog] = useState(0);
  const [picker, setPicker] = useState<0 | 1 | null>(null);
  const [query, setQuery] = useState('');
  const [shares, setShares] = useState('1');
  const [horizon, setHorizon] = useState(5);
  const [assumePeriodStart, setAssumePeriodStart] = useState(false);
  const [risk, setRisk] = useState(false);
  const [retry, setRetry] = useState(0);
  const [result, setResult] = useState<{ key: string; data?: Comparison }>();

  useEffect(() => {
    const controller = new AbortController();
    setCatalogError(false);
    void api.get<CatalogProperty[]>('/properties', { signal: controller.signal, ...scope })
      .then(({ data }) => {
        if (!controller.signal.aborted) setCatalog(data.filter(property => property.status !== 'declined'));
      })
      .catch(() => { if (!controller.signal.aborted) setCatalogError(true); });
    return () => controller.abort();
  }, [retryCatalog, owner, demo]);

  const pair = [first, second].map(id => catalog?.find(property => property.id === id));
  const maxShares = Math.min(2147483647, ...pair.flatMap(p => p && p.totalShares > 0 ? [p.totalShares] : []));
  const count = Number(shares);
  const valid = /^\d+$/.test(shares) && count >= 1 && count <= maxShares;
  const requestKey = JSON.stringify([first, second, count, assumePeriodStart, retry]);
  useEffect(() => {
    if (!first || !second || first === second || !valid) return;
    const controller = new AbortController();
    const timer = setTimeout(() => {
      void api.get<Comparison>('/investment-planner/comparison', {
        params: { first, second, shares: count, assumePeriodStart },
        signal: controller.signal, ...scope,
      }).then(({ data }) => {
        if (controller.signal.aborted) return;
        const [a, b] = data.items;
        if (data.demo !== demo || data.shares !== count || data.items.length !== 2 ||
            a?.id !== first || b?.id !== second || !data.items.every(item =>
              item.forecast && Array.isArray(item.forecast.scenarios) &&
              item.forecast.scenarios.every(s => Array.isArray(s.points)) &&
              Array.isArray(item.forecast.rentalProjection?.points) &&
              Array.isArray(item.forecast.rentalProjection?.missingInputs))) throw new Error('Unexpected comparison');
        setResult({ key: requestKey, data });
      }).catch(() => { if (!controller.signal.aborted) setResult({ key: requestKey }); });
    }, 300);
    return () => { clearTimeout(timer); controller.abort(); };
  }, [first, second, valid, count, assumePeriodStart, requestKey, owner, demo]);
  const selected = valid && result?.key === requestKey ? result : undefined;
  const data = selected?.data;
  const options = catalog?.filter(p => p.id !== (picker === 0 ? second : first)
    && p.title.toLowerCase().includes(query.trim().toLowerCase())).slice(0, 12) ?? [];
  const pick = (index: 0 | 1) => { setQuery(''); setPicker(picker === index ? null : index); };

  return <ScrollView contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled"
    style={styles.page}>
    <View style={styles.row}>
      <Control label={pair[0]?.title ?? data?.items[0].title ?? 'Choose first property'} onPress={() => pick(0)} expanded={picker === 0}/>
      <Control label={pair[1]?.title ?? data?.items[1].title ?? 'Choose second property'} onPress={() => pick(1)} expanded={picker === 1}/>
    </View>
    {picker !== null && <View style={styles.panel}>
      <TextInput accessibilityLabel="Search properties" placeholder="Search properties" keyboardType="default"
        value={query} onChangeText={setQuery} style={styles.input}/>
      {catalogError ? <Control label="Retry loading properties" onPress={() => setRetryCatalog(n => n + 1)}/>
        : !catalog ? <Text style={styles.text}>Loading properties…</Text>
        : options.length === 0 ? <Text style={styles.text}>No matching properties</Text>
        : options.map(p => <Control key={p.id} label={p.title} onPress={() => {
          if (picker === 0) setFirst(p.id); else setSecond(p.id);
          setPicker(null);
        }}/>)}
    </View>}
    <View style={styles.panel}>
      <Text style={styles.heading}>Shares per property</Text>
      <TextInput accessibilityLabel="Shares per property" keyboardType="number-pad" maxLength={10}
        value={shares} onChangeText={setShares} style={styles.input}/>
      {!valid && <Text accessibilityRole="alert" style={styles.text}>Enter a whole number from 1 to {maxShares.toLocaleString('en-US')}.</Text>}
      <Text style={styles.heading}>Horizon · {horizon} {horizon === 1 ? 'year' : 'years'}</Text>
      <View style={styles.row}>{Array.from({ length: 10 }, (_, i) => i + 1).map(year =>
        <Control key={year} label={year + (year === 1 ? ' year' : ' years')} selected={horizon === year} onPress={() => setHorizon(year)}/>)}</View>
      <View style={styles.switchRow}>
        <Text style={[styles.text, styles.flex]}>Assume rent starts at forecast start when the date is unknown</Text>
        <Switch accessibilityLabel="Assume rent starts at forecast start" value={assumePeriodStart} onValueChange={setAssumePeriodStart}/>
      </View>
      <Text style={styles.text}>Forecasts are hypothetical. Values can fall and rental payouts are uncertain.</Text>
    </View>
    {(!first || !second) && <Text style={styles.text}>Choose two different properties to compare.</Text>}
    {first && second && valid && !selected && <Text accessibilityLiveRegion="polite" style={styles.text}>Loading comparison…</Text>}
    {selected && !data && <View style={styles.panel}>
      <Text accessibilityRole="alert" style={styles.text}>Comparison unavailable for the selected properties.</Text>
      <Control label="Retry comparison" onPress={() => setRetry(n => n + 1)}/>
    </View>}
    {data && <>
      {data.demo && <Text style={styles.heading}>Demo</Text>}
      <View style={styles.cards}>{data.items.map((item, i) =>
        <PropertyCard key={item.id} item={item} photo={pair[i]?.imageBase64} owner={owner} demo={demo} horizon={horizon} shares={count} color={comparisonColors[i]}/>)}</View>
      <ComparisonLines key={requestKey + horizon} items={data.items} horizon={horizon}/>
      <ComparisonBars items={data.items} horizon={horizon}/>
      <View style={styles.panel}>
        <Control label="Risk · stress scenario" expanded={risk} onPress={() => setRisk(open => !open)}/>
        {risk && <ComparisonLines key={requestKey + horizon} items={data.items} horizon={horizon} stress/>}
      </View>
    </>}
  </ScrollView>;
}

function PropertyCard({ item, photo, horizon, shares, color, owner, demo }: {
  item: ComparedProperty; photo?: string; owner: string; demo: boolean; horizon: number; shares: number; color: string;
}) {
  const [galleryPhoto, setGalleryPhoto] = useState<string>();
  const [failed, setFailed] = useState<string>();
  useEffect(() => {
    if ((photo && failed !== photo) || galleryPhoto) return;
    const controller = new AbortController();
    void api.get<{ base64Data: string }[]>('/properties/' + encodeURIComponent(item.id) + '/images',
      { signal: controller.signal, ...silent, ...{ investmentOwner: owner, investmentDemo: demo } })
      .then(({ data }) => { if (!controller.signal.aborted) setGalleryPhoto(data[0]?.base64Data); })
      .catch(() => undefined);
    return () => controller.abort();
  }, [item.id, photo, failed, galleryPhoto, owner, demo]);
  const uri = photo && photo !== failed ? photo : galleryPhoto !== failed ? galleryPhoto : undefined;
  const { forecast } = item;
  const base = forecast.scenarios.find(s => s.id === 'base')?.points.find(p => p.year === horizon);
  const { before: beforeRent, after: afterRent } = rentalAmounts(item, horizon);
  return <View style={[styles.panel, styles.flex]}>
    {uri ? <Image accessibilityLabel={item.title + ' photo'} source={{ uri: uri.startsWith('data:') || /^https?:/i.test(uri) ? uri : 'data:image/jpeg;base64,' + uri }} style={styles.photo}
      resizeMode="cover" onError={() => setFailed(uri)}/>
      : <View style={[styles.photo, styles.photoPlaceholder]}><Text style={styles.text}>Photo unavailable</Text></View>}
    <Text accessibilityRole="header" style={[styles.heading, { color }]}>{item.title}</Text>
    <Text style={styles.text}>{item.canApply
      ? (shares > item.purchasableShares ? 'Selected quantity exceeds availability · ' : '') + item.purchasableShares + ' available to purchase'
      : 'Purchase closed'}</Text>
    <Metric label="Offer price per share" value={comparisonMoney(forecast.offerPricePerShare)}/>
    <Metric label="Saved property valuation" value={comparisonMoney(forecast.recordedPropertyPrice)}/>
    <Metric label={'Base change · Year ' + horizon} value={comparisonMoney(base?.unrealizedChangeFromRecordedValue)}/>
    <Metric label="Cumulative rent before fee" value={comparisonMoney(beforeRent)}/>
    <Metric label="Cumulative rent after fee" value={comparisonMoney(afterRent)}/>
    <Text style={styles.text}>{item.rateSource ? item.rateSource + ' · ' + item.ratesAsOf : 'Approved growth rates unavailable'}</Text>
    <Text style={styles.text}>{forecast.rentAssumptions?.startDate
      ? (forecast.rentalStartSource === 'confirmed' ? 'Confirmed rent start · ' : 'Conditional rent start · ') + forecast.rentAssumptions.startDate
      : 'Rent start unavailable'}</Text>
    {forecast.currentRentalFeePercent != null && <Text style={styles.text}>
      {forecast.rentalFeeSource === 'demo' ? 'Demo rental fee' : 'Current rental fee'} · {forecast.currentRentalFeePercent.toLocaleString('en-US')}%
    </Text>}
  </View>;
}

function Metric({ label, value }: { label: string; value: string }) {
  return <View><Text style={styles.text}>{label}</Text><Text style={styles.value}>{value}</Text></View>;
}

function Control({ label, selected, expanded, onPress }: {
  label: string; selected?: boolean; expanded?: boolean; onPress: () => void;
}) {
  return <Pressable accessibilityRole="button" accessibilityState={{ selected, expanded }}
    style={[styles.button, (selected || expanded) && styles.active]} onPress={onPress}>
    <Text style={styles.value}>{label}</Text>
  </Pressable>;
}

const styles = StyleSheet.create({
  page: { flex: 1, backgroundColor: theme.colors.background },
  content: { padding: 14, gap: 12 },
  row: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  cards: { flexDirection: 'row', gap: 8, alignItems: 'stretch' },
  switchRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  flex: { flex: 1 },
  panel: { padding: 10, borderWidth: 1, borderColor: theme.colors.border, borderRadius: 12, gap: 8 },
  heading: { color: theme.colors.text, fontSize: 16, fontWeight: '700' },
  text: { color: theme.colors.textSecondary, fontSize: 13 },
  value: { color: theme.colors.text, fontWeight: '600' },
  input: { borderWidth: 1, borderColor: theme.colors.border, borderRadius: 8, minHeight: 44, paddingHorizontal: 8, color: theme.colors.text },
  button: { minHeight: 44, padding: 8, justifyContent: 'center', borderRadius: 8, backgroundColor: '#f2f7f3' },
  active: { backgroundColor: '#d8ede2' },
  photo: { width: '100%', height: 88, borderRadius: 8 },
  photoPlaceholder: { backgroundColor: '#f2f7f3', justifyContent: 'center', alignItems: 'center' },
});
