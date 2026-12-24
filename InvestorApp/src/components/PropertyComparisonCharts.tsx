import React, { useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import Svg, { Circle, Line, Polyline, Text as SvgText } from 'react-native-svg';
import theme from '../constants/theme';

type Point = { year: number; positionValue: number | null; unrealizedChangeFromRecordedValue: number | null };
type RentalPoint = { year: number; beforeClubFee: number | null; afterClubFee: number | null };
export type ComparedProperty = {
  id: string;
  title: string;
  canApply: boolean;
  purchasableShares: number;
  rateSource: string | null;
  ratesAsOf: string | null;
  forecast: {
    recordedPropertyPrice: number | null;
    offerPricePerShare: number | null;
    rentAssumptions: { startDate: string | null } | null;
    rentalStartSource: string | null;
    rentalFeeSource: string | null;
    currentRentalFeePercent: number | null;
    rentalProjection: { missingInputs: string[]; points: RentalPoint[] };
    scenarios: { id: string; annualGrowthPercent: number; points: Point[] }[];
  };
};

export const comparisonColors = ['#087a4e', '#305f9f'] as const;
const usd = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
const compact = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD', notation: 'compact' });
export const comparisonMoney = (value: number | null | undefined) =>
  typeof value !== 'number' || !Number.isFinite(value) ? 'Unavailable' : usd.format(value);

export function rentalAmounts(item: ComparedProperty, year: number) {
  const { missingInputs, points } = item.forecast.rentalProjection;
  const point = points.find(p => p.year === year);
  return {
    before: missingInputs.some(key => key !== 'rentFeePercent') ? null : point?.beforeClubFee ?? null,
    after: missingInputs.length ? null : point?.afterClubFee ?? null,
  };
}

export function ComparisonLines({ items, horizon, stress = false }: {
  items: ComparedProperty[]; horizon: number; stress?: boolean;
}) {
  const [selected, setSelected] = useState(horizon);
  const year = Math.min(selected, horizon);
  const scenarios = stress ? [{ id: 'negative', name: 'Stress' }] :
    [{ id: 'base', name: 'Base' }, { id: 'optimistic', name: 'Optimistic' }];
  const series = items.flatMap((item, index) => scenarios.map(({ id, name }) => ({
    key: item.id + id, name: item.title + ' · ' + name, color: comparisonColors[index],
    rate: item.forecast.scenarios.find(s => s.id === id)?.annualGrowthPercent,
    dashed: id === 'optimistic', points: item.forecast.scenarios.find(s => s.id === id)?.points.filter(p => p.year <= horizon) ?? [],
  })));
  const values = series.flatMap(s => s.points.flatMap(p => p.positionValue === null ? [] : [p.positionValue]));
  const ceiling = Math.max(1, ...values);
  const x = (point: number) => 63 + 237 * point / horizon;
  const y = (amount: number) => 126 - 104 * amount / ceiling;

  return <View style={styles.panel}>
    <Text accessibilityRole="header" style={styles.heading}>{stress ? 'Stress position values' : 'Projected position values'}</Text>
    {!stress && <Text style={styles.label}>Solid lines show base scenarios. Dashed lines show optimistic scenarios.</Text>}
    {values.length > 0 ? <>
      <Svg width="100%" height={155} viewBox="0 0 320 155" accessible={false}>
        {[0, ceiling / 2, ceiling].map(value => <React.Fragment key={value}>
          <Line x1={63} x2={300} y1={y(value)} y2={y(value)} stroke={theme.colors.border}/>
          <SvgText x={58} y={y(value) + 4} textAnchor="end" fontSize={10} fill={theme.colors.text}>{compact.format(value)}</SvgText>
        </React.Fragment>)}
        <Line x1={x(year)} x2={x(year)} y1={16} y2={126} stroke="#8ca598" strokeDasharray={[3, 4]}/>
        {series.map(s => <React.Fragment key={s.key}>{s.points.map((point, index) => {
          const amount = point.positionValue;
          const previous = s.points[index - 1];
          if (amount === null) return null;
          return <React.Fragment key={point.year}>
            {previous?.positionValue != null && <Polyline
              points={x(previous.year) + ',' + y(previous.positionValue) + ' ' + x(point.year) + ',' + y(amount)}
              stroke={s.color} strokeWidth={2} strokeDasharray={s.dashed ? [4, 3] : undefined}/>}
            <Circle cx={x(point.year)} cy={y(amount)} r={point.year === year ? 4.5 : 2.5}
              fill={s.dashed ? theme.colors.white : s.color} stroke={s.color}/>
            <Circle cx={x(point.year)} cy={y(amount)} r={10} fill="transparent" onPress={() => setSelected(point.year)}/>
          </React.Fragment>;
        })}</React.Fragment>)}
        <SvgText x={63} y={148} fontSize={11} fill={theme.colors.text}>Start</SvgText>
        <SvgText x={300} y={148} textAnchor="end" fontSize={11} fill={theme.colors.text}>Year {horizon}</SvgText>
      </Svg>
      <View style={styles.controls}>{Array.from({ length: horizon + 1 }, (_, i) => i).map(point =>
        <Pressable key={point} accessibilityRole="button" accessibilityLabel={(stress ? 'Stress chart' : 'Value chart') + (point ? ' year ' + point : ' start')}
          accessibilityState={{ selected: year === point }} onPress={() => setSelected(point)}
          style={[styles.year, year === point && styles.active]}>
          <Text style={styles.label}>{point || 'Start'}</Text>
        </Pressable>)}</View>
    </> : <Text style={styles.label}>Forecast values unavailable</Text>}
    <View accessibilityLiveRegion="polite">
      <Text style={styles.heading}>{year ? 'Selected year · ' + year : 'At forecast start'}</Text>
      {series.map(s => <Text key={s.key} style={[styles.label, { color: s.color }]}>
        {s.name}{s.rate == null ? '' : ' (' + s.rate.toLocaleString('en-US') + '%/yr)'} · {comparisonMoney(s.points.find(p => p.year === year)?.positionValue)}
      </Text>)}
    </View>
  </View>;
}

export function ComparisonBars({ items, horizon }: { items: ComparedProperty[]; horizon: number }) {
  const rental = items.map(item => {
    const { before, after } = rentalAmounts(item, horizon);
    return [{ label: 'Before fee', amount: before }, { label: 'After fee', amount: after }];
  });
  const values = items.map(item => ['base', 'optimistic'].map(id => ({
    label: id === 'base' ? 'Base' : 'Optimistic',
    amount: item.forecast.scenarios.find(s => s.id === id)?.points.find(p => p.year === horizon)?.positionValue ?? null,
  })));
  return <>
    <Bars title={'Projected position values · Year ' + horizon} items={items} groups={values}/>
    <Bars title={'Cumulative modeled rent · Year ' + horizon} items={items} groups={rental}/>
  </>;
}

function Bars({ title, items, groups }: {
  title: string; items: ComparedProperty[]; groups: { label: string; amount: number | null }[][];
}) {
  const ceiling = Math.max(1, ...groups.flatMap(group => group.map(({ amount }) => amount ?? 0)));
  return <View style={styles.panel}>
    <Text accessibilityRole="header" style={styles.heading}>{title}</Text>
    <View style={styles.columns}>{items.map((item, index) => <View key={item.id} style={styles.column}>
      <Text style={[styles.heading, { color: comparisonColors[index] }]}>{item.title}</Text>
      <View style={styles.columns}>{groups[index].map(({ label, amount }, metric) =>
        <View key={label} style={styles.column} accessibilityLabel={item.title + ' · ' + label + ' · ' + comparisonMoney(amount)}>
          <View style={styles.barTrack}>
            {amount !== null && <View style={{ height: 72 * amount / ceiling, backgroundColor: comparisonColors[index],
              opacity: metric === 0 ? 0.55 : 1 }}/>}
          </View>
          <Text style={styles.label}>{label}</Text>
          <Text style={styles.label}>{comparisonMoney(amount)}</Text>
        </View>)}</View>
    </View>)}</View>
  </View>;
}

const styles = StyleSheet.create({
  panel: { padding: 10, borderColor: theme.colors.border, borderWidth: 1, borderRadius: 12, gap: 7 },
  heading: { fontSize: 14, color: theme.colors.text, fontWeight: '700' },
  label: { color: theme.colors.textSecondary, fontSize: 13 },
  controls: { flexDirection: 'row', flexWrap: 'wrap', gap: 4 },
  year: { minWidth: 44, minHeight: 44, padding: 4, justifyContent: 'center', alignItems: 'center', borderRadius: 8, backgroundColor: '#f2f7f3' },
  active: { backgroundColor: '#d8ede2' },
  columns: { flexDirection: 'row', gap: 8 },
  column: { flex: 1, gap: 4 },
  barTrack: { height: 76, justifyContent: 'flex-end', borderBottomWidth: 1, borderColor: theme.colors.border },
});
