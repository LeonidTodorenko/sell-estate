import React, { useEffect, useRef, useState } from 'react';
import { Animated, Pressable, StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import Svg, { Circle, Path } from 'react-native-svg';
import theme from '../constants/theme';

export type AllocationAmount = { id?: string; label: string; value: number };
const colors = ['#087a4e', '#3c91a0', '#a66b2b', '#7b6ab1', '#4979b2', '#a34c62'];
const keyOf = (row: AllocationAmount) => row.id ?? row.label;

export function prepareAllocation(items: AllocationAmount[]) {
  const valid = items.every(row => Number.isFinite(row.value));
  const positive = valid ? items.filter(row => row.value > 0)
    .sort((a, b) => b.value - a.value || a.label.localeCompare(b.label)) : [];
  const total = positive.reduce((sum, row) => sum + row.value, 0);
  return { positive, total: Number.isFinite(total) ? total : 0,
    negative: valid ? items.filter(row => row.value < 0) : [], valid: valid && Number.isFinite(total) };
}

function arc(start: number, end: number) {
  const point = (angle: number) => [60 + 46 * Math.cos(angle), 60 + 46 * Math.sin(angle)];
  const a = point(start), b = point(end);
  return `M ${a[0]} ${a[1]} A 46 46 0 ${end - start > Math.PI ? 1 : 0} 1 ${b[0]} ${b[1]}`;
}

export default function AssetAllocation({ title, items, description, russian = false }: {
  title: string; items: AllocationAmount[]; description: string; russian?: boolean;
}) {
  const [selection, setSelection] = useState<string>();
  const opacity = useRef(new Animated.Value(0)).current;
  const { width } = useWindowDimensions();
  const { positive: rows, total, negative, valid } = prepareAllocation(items);
  const selected = rows.find(row => keyOf(row) === selection);
  const money = new Intl.NumberFormat(russian ? 'ru-RU' : 'en-US', { style: 'currency', currency: 'USD' });
  const percent = new Intl.NumberFormat(russian ? 'ru-RU' : 'en-US', { style: 'percent', maximumFractionDigits: 1 });
  const size = Math.min(176, Math.max(100, width - 64));
  useEffect(() => {
    const animation = Animated.timing(opacity, { toValue: 1, duration: 300, useNativeDriver: true });
    animation.start();
    return () => animation.stop();
  }, [opacity]);
  let angle = -Math.PI / 2;
  const select = (key: string) => setSelection(previous => previous === key ? undefined : key);
  const share = (value: number) => value / total < 0.0005 ? (russian ? '< 0,1 %' : '< 0.1%') : percent.format(value / total);
  return <View style={styles.card}>
    <Text accessibilityRole="header" style={styles.title}>{title}</Text>
    <Text style={styles.text}>{description}</Text>
    {valid && total > 0 ? <>
      <Animated.View style={[styles.visual, { width: size, height: size, opacity }]}>
        <Svg width={size} height={size} viewBox="0 0 120 120" accessible={false}>
          {rows.map((row, index) => {
            const start = angle;
            angle += row.value / total * Math.PI * 2;
            const props = { fill: 'none', stroke: colors[index % colors.length],
              strokeWidth: row === selected ? 22 : 18, onPress: () => select(keyOf(row)) };
            return rows.length === 1
              ? <Circle key={keyOf(row)} cx={60} cy={60} r={46} {...props}/>
              : <Path key={keyOf(row)} d={arc(start, angle)} {...props}/>;
          })}
        </Svg>
        <View pointerEvents="none" style={styles.selection} accessibilityLiveRegion="polite">
          <Text numberOfLines={2} style={styles.center}>{selected?.label ?? (russian ? 'Итого' : 'Total')}</Text>
          <Text adjustsFontSizeToFit numberOfLines={1} style={styles.center}>{money.format(selected?.value ?? total)}</Text>
          {selected && <Text style={styles.center}>{share(selected.value)}</Text>}
        </View>
      </Animated.View>
      {negative.length > 0 && <Text style={styles.text}>{russian ? 'Итог диаграммы включает только положительные суммы.' : 'Chart total includes positive amounts only.'}</Text>}
      {rows.map((row, index) => <Pressable key={keyOf(row)}
        accessibilityRole="button" accessibilityState={{ selected: row === selected }}
        accessibilityLabel={`${row.label}, ${money.format(row.value)}, ${share(row.value)}`}
        style={[styles.row, row === selected && styles.active]} onPress={() => select(keyOf(row))}>
        <View style={[styles.dot, { backgroundColor: colors[index % colors.length] }]}/>
        <Text style={styles.label}>{row.label}</Text>
        <Text style={styles.text}>{money.format(row.value)} ({share(row.value)})</Text>
      </Pressable>)}
    </> : <Text style={styles.text}>{russian ? 'Нет данных для диаграммы' : 'Chart data unavailable'}</Text>}
    {negative.length > 0 && <>
      <Text accessibilityRole="header" style={styles.title}>{russian ? 'Отрицательные суммы' : 'Negative amounts'}</Text>
      {negative.map(row => <View key={keyOf(row)} style={styles.row}>
        <Text style={styles.label}>{row.label}</Text><Text style={styles.text}>{money.format(row.value)}</Text>
      </View>)}
    </>}
  </View>;
}

const styles = StyleSheet.create({
  card: { padding: 14, borderRadius: 16, backgroundColor: theme.colors.surface, gap: 8 },
  title: { color: theme.colors.text, fontWeight: '700', fontSize: 16 },
  text: { color: theme.colors.textSecondary, flexShrink: 1 },
  visual: { alignSelf: 'center', alignItems: 'center', justifyContent: 'center' },
  selection: { position: 'absolute', width: '52%', gap: 2 },
  center: { color: theme.colors.text, fontSize: 11, textAlign: 'center' },
  row: { flexDirection: 'row', alignItems: 'center', flexWrap: 'wrap', minHeight: 44, gap: 8, paddingHorizontal: 8 },
  active: { backgroundColor: '#e7f4ed', borderRadius: 8 },
  dot: { width: 10, height: 10, borderRadius: 5 },
  label: { color: theme.colors.text, flexGrow: 1, flexShrink: 1 },
});
