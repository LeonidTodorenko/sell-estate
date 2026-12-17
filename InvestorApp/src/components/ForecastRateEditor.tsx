import React, { useState } from 'react';
import { Alert, Pressable, Text, TextInput, View } from 'react-native';
import api from '../api';
import theme from '../constants/theme';

type Approval = { rates: { negative: number; base: number; optimistic: number }; source: string; asOf: string };
export default function ForecastRateEditor({ propertyId }: { propertyId?: string }) {
  const [open, setOpen] = useState(false);
  const [values, setValues] = useState(['', '', '', '', '']);
  const [status, setStatus] = useState('');
  const [busy, setBusy] = useState(false);
  const params = propertyId ? { propertyId } : {};
  const load = async () => {
    setBusy(true);
    try {
      const { data } = await api.get<{ approval: Approval | null; current: boolean }>('/admin/forecast-rates', { params } as any);
      const a = data.approval;
      setValues(a ? [String(a.rates.negative), String(a.rates.base), String(a.rates.optimistic), a.source, a.asOf] : ['', '', '', '', '']);
      setStatus(a ? data.current ? 'Current approval' : 'Approval expired' : 'No approval recorded');
    } catch { setStatus('Unable to load forecast rates.'); }
    finally { setBusy(false); }
  };
  const save = async () => {
    const [negative, base, optimistic] = values.slice(0, 3).map(Number);
    if (values.slice(0, 3).some(v => !v.trim()) || ![negative, base, optimistic].every(Number.isFinite) ||
        negative < -100 || negative >= 0 || negative > base || base > optimistic || optimistic > 100 ||
        !values[3].trim() || !/^\d{4}-\d{2}-\d{2}$/.test(values[4])) {
      setStatus('Enter ordered rates, a negative stress rate, source and approval date.'); return;
    }
    Alert.alert('Approve forecast rates?', 'These rates will be available for investment scenarios.', [
      { text: 'Cancel', style: 'cancel' }, { text: 'Approve', onPress: () => {
        setBusy(true);
        void api.put('/admin/forecast-rates', { rates: { negative, base, optimistic }, source: values[3].trim(), asOf: values[4] }, { params } as any)
          .then(() => setStatus('Approval saved')).catch(() => setStatus('Approval could not be saved.')).finally(() => setBusy(false));
      } },
    ]);
  };
  return <View style={{ gap: 8, padding: 10 }}>
    <Pressable accessibilityRole="button" onPress={() => { setOpen(!open); if (!open) void load(); }}>
      <Text style={{ color: theme.colors.text, fontWeight: '700' }}>{propertyId ? 'Property forecast rates' : 'Global forecast rates'}</Text>
    </Pressable>
    {open && <>
      {['Stress growth (%)', 'Base growth (%)', 'Optimistic growth (%)', 'Source', 'Approval date YYYY-MM-DD'].map((label, i) =>
        <TextInput key={label} accessibilityLabel={label} placeholder={label} value={values[i]} editable={!busy}
          onChangeText={value => setValues(old => old.map((v, j) => i === j ? value : v))}
          style={{ borderWidth: 1, borderColor: '#b6c8bc', borderRadius: 8, padding: 8, color: theme.colors.text }}/>)}
      <Text style={{ color: theme.colors.textSecondary }}>{status}</Text>
      <Pressable accessibilityRole="button" disabled={busy} onPress={() => void save()}><Text style={{ color: theme.colors.text }}>Review approval</Text></Pressable>
    </>}
  </View>;
}
