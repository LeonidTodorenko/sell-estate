import React, { useState } from 'react';
import { Text,   StyleSheet, ScrollView, Alert, View } from 'react-native';
import { NativeStackScreenProps } from '@react-navigation/native-stack';
import { KeyboardAvoidingView, Platform } from 'react-native';
import { RootStackParamList } from '../navigation/AppNavigator';
import api from '../api';
import StyledInput from '../components/StyledInput';
import { useFocusEffect } from '@react-navigation/native';
import { useCallback } from 'react';
import DateTimePicker from '@react-native-community/datetimepicker';
import { TouchableOpacity } from 'react-native';
import BlueButton from '../components/BlueButton';
import theme from '../constants/theme';
import * as DocumentPicker from '@react-native-documents/picker';


type Props = NativeStackScreenProps<RootStackParamList, 'PropertyForm'>;

type MediaType = 'image' | 'video';

type PropertyMedia = {
  id: string;
  type: MediaType;
  url?: string | null;     
  createdAt?: string;
};


const PropertyFormScreen = ({ route, navigation }: Props) => {
  const existing = route.params?.property;

  const [title, setTitle] = useState(existing?.title || '');
  const [location, setLocation] = useState(existing?.location || '');
  const [price, setPrice] = useState(existing?.price?.toString() || '');
  const [totalShares, setTotalShares] = useState(existing?.totalShares?.toString() || '');
  const [availableShares, setAvailableShares] = useState(existing?.availableShares?.toString() || '');
  const [upfrontPayment, setUpfrontPayment] = useState(existing?.upfrontPayment?.toString() || '');
  
  const [monthlyRentalIncome, setMonthlyRentalIncome] = useState(existing?.monthlyRentalIncome?.toString() || '');
 
  const [realPrice, setRealPrice] = useState(existing?.realPrice != null && existing.realPrice > 0 ? existing.realPrice.toString() : '');

  const [listingType, setListingType] = useState(existing?.listingType || 'sale');
  const [buybackPricePerShare, setBuybackPricePerShare] = useState(existing?.buybackPricePerShare?.toString() || '');
  const [latitude, setLatitude] = useState(existing?.latitude?.toString() || '');
  const [longitude, setLongitude] = useState(existing?.longitude?.toString() || '');
   const [videoUrl, setVideoUrl] = useState(existing?.videoUrl || '');

   const [about, setAbout] = useState(existing?.about || '');
const [expectedYieldText, setExpectedYieldText] = useState(existing?.expectedYieldText || '');
const [plannedSaleDate, setPlannedSaleDate] = useState<Date>(
  existing?.plannedSaleDate ? new Date(existing.plannedSaleDate) : new Date()
);

  //const [deadline, setDeadline] = useState(existing?.applicationDeadline?.split('T')[0] || '');
  const [deadline, setDeadline] = useState<Date>(existing?.applicationDeadline ? new Date(existing.applicationDeadline) : new Date());
  //const [lastPayoutDate, setLastPayoutDate] = useState(existing?.lastPayoutDate?.split('T')[0] || '');
  const [lastPayoutDate, setLastPayoutDate] = useState<Date>(existing?.lastPayoutDate ? new Date(existing.lastPayoutDate) : new Date());
  //const [completionDate, setCompletionDate] = useState(    existing?.expectedCompletionDate?.split('T')[0] || ''  );
  const [completionDate, setCompletionDate] = useState<Date>(existing?.expectedCompletionDate ? new Date(existing.expectedCompletionDate) : new Date());

  const [showDeadlinePicker, setShowDeadlinePicker] = useState(false);
  const [showCompletionDatePicker, setShowCompletionDatePicker] = useState(false);
  const [showLastPayoutDatePicker, setShowLastPayoutDatePicker] = useState(false);

  const [showPlannedSaleDatePicker, setShowPlannedSaleDatePicker] = useState(false);

  const [media, setMedia] = useState<PropertyMedia[]>([]);
const [uploading, setUploading] = useState(false);

const [presentationPdfUrl, setPresentationPdfUrl] = useState<string | null>(
  existing?.presentationPdfUrl || null
);
const [presentationPdfName, setPresentationPdfName] = useState<string | null>(
  existing?.presentationPdfName || null
);
const [uploadingPdf, setUploadingPdf] = useState(false);
  

  const initializeForm = useCallback(() => {
    const existing = route.params?.property;

   
    setTitle(existing?.title || '');
    setLocation(existing?.location || '');
    setPrice(existing?.price?.toString() || '');
    setTotalShares(existing?.totalShares?.toString() || '');
    setAvailableShares(existing?.availableShares?.toString() || '');
    setUpfrontPayment(existing?.upfrontPayment?.toString() || '');
    setDeadline(existing?.applicationDeadline ? new Date(existing.applicationDeadline) : new Date());
    //setDeadline(existing?.applicationDeadline?.split('T')[0] || '');
    setCompletionDate(existing?.expectedCompletionDate ? new Date(existing.expectedCompletionDate) : new Date());
    //setCompletionDate(existing?.expectedCompletionDate?.split('T')[0] || '');
    setLastPayoutDate(existing?.lastPayoutDate ? new Date(existing.lastPayoutDate) : new Date());
    //setLastPayoutDate(existing?.lastPayoutDate?.split('T')[0] || '');
    setMonthlyRentalIncome(existing?.monthlyRentalIncome?.toString() || '');
    setRealPrice(existing?.realPrice != null && existing.realPrice > 0 ? existing.realPrice.toString() : '');
    setListingType(existing?.listingType || 'sale');
    setBuybackPricePerShare(existing?.buybackPricePerShare?.toString() || '');
    setLatitude(existing?.latitude?.toString() || '');
    setLongitude(existing?.longitude?.toString() || '');
     setVideoUrl(existing?.videoUrl || '');
 setPresentationPdfUrl(existing?.presentationPdfUrl || null);
    setPresentationPdfName(existing?.presentationPdfName || null);
     setAbout(existing?.about || '');
setExpectedYieldText(existing?.expectedYieldText || '');
setPlannedSaleDate(existing?.plannedSaleDate ? new Date(existing.plannedSaleDate) : new Date());

      const loadMedia = async () => {
    if (!existing?.id) {
      setMedia([]);
      return;
    }
    try {
      const res = await api.get(`/properties/${existing.id}/media`);
    
      const normalized: PropertyMedia[] = (res.data ?? []).map((m: any) => ({
        id: m.id,
       type: m.type === 2 ? 'video' : 'image',
        url: m.url,
        createdAt: m.createdAt,
      }));
      setMedia(normalized);
    } catch (e) {
      console.warn('Failed to load media', e);
    }
  };

  loadMedia();
  }, [route.params]);

  useFocusEffect(
  useCallback(() => {
    initializeForm();
  }, [initializeForm])
);

  

 const pickAndUploadMedia = async () => {
  if (!existing?.id) {
    Alert.alert('Info', 'Save property first, then upload media.');
    return;
  }

  try {
   // console.log('DocumentPicker', DocumentPicker);
   // Alert.alert(DocumentPicker + "1") ;
    const results = await DocumentPicker.pick({
      type: ['image/*', 'video/*'],
      allowMultiSelection: false,
   copyTo: 'cachesDirectory',
    });

    const res = results[0];
    if (!res) return;
 
   const uri = (res as any).fileCopyUri ?? res.uri;
   if (!uri) throw new Error('No file URI');



    setUploading(true);

    const form = new FormData();
    form.append('file', {
      uri:  uri,
      name: res.name ?? `upload-${Date.now()}`,
      type: res.type ?? 'application/octet-stream',
    } as any);

//        console.log('upload uri', uri);
// console.log('isFormData', form instanceof FormData);
 
    await api.post(`/properties/${existing.id}/media/upload`, form
      , {  timeout: 5 * 60 * 1000, transformRequest: (d) => d } // 5 минут
      //, {      headers: { 'Content-Type': 'multipart/form-data' },    }
    );

    const listRes = await api.get(`/properties/${existing.id}/media`);
    const normalized: PropertyMedia[] = (listRes.data ?? []).map((m: any) => ({
      id: m.id,
      type: m.type === 2 ? 'video' : 'image',
      url: m.url ?? null,
      createdAt: m.createdAt,
    }));
    setMedia(normalized);

    Alert.alert('Success', 'Uploaded!');
  } catch (err: any) {
    if (err?.code === 'DOCUMENT_PICKER_CANCELED') return;
    console.error(err);
    Alert.alert('Error', err?.message ?? 'Upload failed');


    

  } finally {
    setUploading(false);
  }
};

const pickAndUploadPresentationPdf = async () => {
  if (!existing?.id) {
    Alert.alert('Info', 'Save property first, then upload PDF.');
    return;
  }

  try {
    const results = await DocumentPicker.pick({
      type: ['application/pdf'],
      allowMultiSelection: false,
      copyTo: 'cachesDirectory',
    });

    const res = results[0];
    if (!res) return;

    const uri = (res as any).fileCopyUri ?? res.uri;
    if (!uri) throw new Error('No file URI');

    setUploadingPdf(true);

    const form = new FormData();
    form.append('file', {
      uri,
      name: res.name ?? `presentation-${Date.now()}.pdf`,
      type: res.type ?? 'application/pdf',
    } as any);

    const uploadRes = await api.post(
      `/properties/${existing.id}/presentation/upload`,
      form,
      {
        timeout: 5 * 60 * 1000,
        transformRequest: (d) => d,
      }
    );

    setPresentationPdfUrl(uploadRes.data?.url ?? null);
    setPresentationPdfName(uploadRes.data?.fileName ?? res.name ?? 'presentation.pdf');

    Alert.alert('Success', 'PDF uploaded!');
  } catch (err: any) {
    if (err?.code === 'DOCUMENT_PICKER_CANCELED') return;
    console.error(err);
    Alert.alert('Error', err?.message ?? 'PDF upload failed');
  } finally {
    setUploadingPdf(false);
  }
};

const deletePresentationPdf = async () => {
  if (!existing?.id) return;

  try {
    await api.delete(`/properties/${existing.id}/presentation`);
    setPresentationPdfUrl(null);
    setPresentationPdfName(null);
    Alert.alert('Success', 'PDF deleted');
  } catch (e: any) {
    console.error(e);
    Alert.alert('Error', e?.message ?? 'Failed to delete PDF');
  }
};

// function toErrorMessage(err: any): string {
//   // axios
//   const status = err?.response?.status;
//   const data = err?.response?.data;

//   if (status) {
//     return `HTTP ${status}: ${typeof data === 'string' ? data : JSON.stringify(data)}`;
//   }

//   if (err instanceof Error) {
//     return err.message;
//   }

//   if (typeof err === 'string') return err;

//   try {
//     return JSON.stringify(err);
//   } catch {
//     return String(err);
//   }
// }



const deleteMedia = async (mediaId: string) => {
  try {
    await api.delete(`/properties/media/${mediaId}`);
    if (existing?.id) {
      const listRes = await api.get(`/properties/${existing.id}/media`);
    const normalized: PropertyMedia[] = (listRes.data ?? []).map((m: any) => ({
        id: m.id,
        type: m.type === 2 ? 'video' : 'image',
        url: m.url,
        createdAt: m.createdAt,
      }));

      setMedia(normalized);
    }
  } catch (e: any) {
    console.error(e);
    Alert.alert('Error', e?.message ?? 'Failed to delete');
  }
};

  const handleSubmit = async () => {
    if (!title || !location || !price ) {
      Alert.alert('Validation', 'Please fill all required fields');
      return;
    }

       if (videoUrl && !videoUrl.startsWith('http')) {
      Alert.alert('Validation', 'Video URL must start with http/https');
      return;
    }


 let  payload: any = {
  title,
  location,
  price: parseFloat(price),
  //totalShares: totalShares != null ? parseInt(totalShares, 10) : 0,
  //availableShares: availableShares != null ? parseInt(availableShares, 10) : 0,
  upfrontPayment: upfrontPayment != null ?  parseFloat(upfrontPayment) || 0  : 0,
  applicationDeadline: deadline.toISOString(),//new Date(deadline).toISOString(),
  listingType,
buybackPricePerShare: buybackPricePerShare.trim()  ? parseFloat(buybackPricePerShare)  : null,
latitude: latitude.trim() ? parseFloat(latitude) : 0,
longitude: longitude.trim() ? parseFloat(longitude) : 0,
  expectedCompletionDate: completionDate.toISOString(),//new Date(completionDate).toISOString(),
  monthlyRentalIncome: parseFloat(monthlyRentalIncome) || 0,
  lastPayoutDate: lastPayoutDate.toISOString(),//new Date(lastPayoutDate).toISOString(),
  plannedSaleDate: plannedSaleDate.toISOString(),
  about: about.trim() || null,
  expectedYieldText: expectedYieldText.trim() || null,
  //realPrice: parseFloat(realPrice) || parseFloat(price),
  videoUrl: videoUrl.trim() || null,
};

    if (existing?.id) {
      payload.totalShares = parseInt(totalShares, 10);
      payload.availableShares = parseInt(availableShares, 10);
      if (realPrice.trim() && !(Number.isFinite(Number(realPrice)) && Number(realPrice) > 0)) {
        Alert.alert('Validation', 'Enter a positive real price or leave it unknown.');
        return;
      }
      payload.realPrice = realPrice.trim() ? Number(realPrice) : existing.realPrice === 0 ? 0 : null;
    }

    try {
       const res = existing?.id
        ? await api.put(`/properties/${existing.id}`, payload )
        : await api.post('/properties', payload );

      if (res.status === 202) {
        Alert.alert('Sent to moderation', 'Price change needs approval.');
        navigation.goBack();
        return;
      }
      if (res.status >= 200 && res.status < 300) {
        Alert.alert('Success', existing?.id ? 'Property updated' : 'Property created');
        navigation.goBack();
      } else {
        const msg = res.data?.message ?? 'Failed to save';
        Alert.alert('Error', msg);
      }
    }    
     catch (error: any) {
          let message = 'Failed to save property ';
          console.error(error);
          if (error.response && error.response.data) {
            message = JSON.stringify(error.response.data);
          } else if (error.message) {
            message = error.message;
          }
          Alert.alert('Error', 'Failed to save property ' + message);
        }
  };

  return (
    <KeyboardAvoidingView
  style={{ flex: 1 }}
  behavior={Platform.OS === 'ios' ? 'padding' : undefined}
> 
    <ScrollView style={styles.container} contentContainerStyle={{ paddingBottom: 40 }}>
      <Text style={styles.title}>{existing ? 'Edit' : 'Add'} Property</Text>
      
      <Text>Title</Text>
      <StyledInput style={styles.input} placeholder="Title" value={title} onChangeText={setTitle} />
       <Text>Location</Text>
      <StyledInput style={styles.input} placeholder="Location" value={location} onChangeText={setLocation} />
      <Text>Price</Text>
      <StyledInput style={styles.input} placeholder="Price" keyboardType="numeric" value={price}  onChangeText={setPrice}       />
      {existing && (
        <Text>Total Shares</Text>
      )}
      {existing && (
        <StyledInput style={styles.input} placeholder="Total Shares" keyboardType="numeric" value={totalShares} onChangeText={setTotalShares} />
      )}
       {existing && (
        <Text>Available Shares</Text>
      )}
      {existing && (
       <StyledInput style={styles.input} placeholder="Available Shares" keyboardType="numeric" value={availableShares} onChangeText={setAvailableShares} />
      )}
      {existing && (
        <Text>Real Price</Text>
      )}
      {existing && (
        <StyledInput
        style={styles.input}
        placeholder="Real Price"
        keyboardType="numeric"
        value={realPrice}
        onChangeText={setRealPrice}
      />
      )}
      <Text>Upfront Payment</Text>
      <StyledInput style={styles.input} placeholder="Upfront Payment" keyboardType="numeric" value={upfrontPayment} onChangeText={setUpfrontPayment} />
      {/* <Text>Application Deadline</Text>
      <StyledInput style={styles.input} placeholder="Application Deadline (YYYY-MM-DD)" value={deadline} onChangeText={setDeadline} /> */}
      <Text>Application Deadline</Text>
      <TouchableOpacity onPress={() => setShowDeadlinePicker(true)}>
        <StyledInput
          style={styles.input}
          value={deadline.toDateString()}
          editable={false}
          pointerEvents="none"
        />
      </TouchableOpacity>

      {showDeadlinePicker && (
        <DateTimePicker
          value={deadline}
          mode="date"
          display={Platform.OS === 'ios' ? 'spinner' : 'default'}
          onChange={(event, selectedDate) => {
            setShowDeadlinePicker(false);
            if (selectedDate) setDeadline(selectedDate);
          }}
        />
      )}

      <Text>Listing Type:</Text>
      <BlueButton
        title={listingType === 'sale' ? 'For Sale (Tap to switch)' : 'For Rent (Tap to switch)'}
        onPress={() => setListingType(listingType === 'sale' ? 'rent' : 'sale')}
      />
      <Text>Buyback price per share</Text>
      <StyledInput style={styles.input} placeholder="BuybackPricePerShare" keyboardType="numeric" value={buybackPricePerShare} onChangeText={setBuybackPricePerShare} />
      <Text>Latitude</Text>
      <StyledInput style={styles.input} placeholder="Latitude" keyboardType="numeric" value={latitude} onChangeText={setLatitude} />
       <Text>Longitude</Text>
      <StyledInput style={styles.input} placeholder="Longitude" keyboardType="numeric" value={longitude} onChangeText={setLongitude} />
      
      <Text>Expected Completion Date</Text>
      <TouchableOpacity onPress={() => setShowCompletionDatePicker(true)}>
        <StyledInput
          style={styles.input}
          value={completionDate.toDateString()}
          editable={false}
          pointerEvents="none"
        />
      </TouchableOpacity>

     <Text>Planned Sale Date</Text>
<TouchableOpacity onPress={() => setShowPlannedSaleDatePicker(true)}>
  <StyledInput
    style={styles.input}
    value={plannedSaleDate.toDateString()}
    editable={false}
    pointerEvents="none"
  />
</TouchableOpacity>

{showPlannedSaleDatePicker && (
  <DateTimePicker
    value={plannedSaleDate}
    mode="date"
    display={Platform.OS === 'ios' ? 'spinner' : 'default'}
    onChange={(event, selectedDate) => {
      setShowPlannedSaleDatePicker(false);
      if (selectedDate) setPlannedSaleDate(selectedDate);
    }}
  />
)}
      
      {/* <StyledInput style={styles.input} placeholder="Expected Completion Date (YYYY-MM-DD)" value={completionDate} onChangeText={setCompletionDate} /> */}

      {showCompletionDatePicker && (
  <DateTimePicker
    value={completionDate}
    mode="date"
    display={Platform.OS === 'ios' ? 'spinner' : 'default'}
    onChange={(event, selectedDate) => {
      setShowCompletionDatePicker(false);
      if (selectedDate) setCompletionDate(selectedDate);
    }}
  />
)}
      
      <Text>Monthly Rental Income</Text>
      <StyledInput style={styles.input} placeholder="Monthly Rental Income" keyboardType="numeric" value={monthlyRentalIncome} onChangeText={setMonthlyRentalIncome} />

      <Text>Expected Yield Text</Text>
<StyledInput
  style={styles.input}
  placeholder="12-15% per annum (est.)"
  value={expectedYieldText}
  onChangeText={setExpectedYieldText}
/>

<Text>About</Text>
<StyledInput
  style={[styles.input, styles.textArea]}
  placeholder="Property description"
  value={about}
  onChangeText={setAbout}
  multiline
  numberOfLines={6}
/>
       
       <Text>Last Payout Date </Text>
       <TouchableOpacity onPress={() => setShowLastPayoutDatePicker(true)}>
        <StyledInput
          style={styles.input}
          value={lastPayoutDate.toDateString()}
          editable={false}
          pointerEvents="none"
        />
      </TouchableOpacity>

      {showLastPayoutDatePicker && (
        <DateTimePicker
          value={lastPayoutDate}
          mode="date"
          display={Platform.OS === 'ios' ? 'spinner' : 'default'}
          onChange={(event, selectedDate) => {
            setShowLastPayoutDatePicker(false);
            if (selectedDate) setLastPayoutDate(selectedDate);
          }}
        />
      )}
      {/* <StyledInput style={styles.input} placeholder="Last Payout Date (YYYY-MM-DD)" value={lastPayoutDate} onChangeText={setLastPayoutDate} /> */}

           <Text>Video URL (YouTube)</Text>
        <StyledInput
          style={styles.input}
          placeholder="https://www.youtube.com/watch?v=..."
          value={videoUrl}
          onChangeText={setVideoUrl}
          autoCapitalize="none"
        />




        {existing?.id && (
  <View style={styles.mediaBlock}>
    <Text style={styles.mediaTitle}>Video files</Text>

    <BlueButton
      title={uploading ? 'Uploading...' : 'Upload image/video'}
      onPress={pickAndUploadMedia}
      disabled={uploading}
    />

    {media.length === 0 ? (
      <Text style={{ marginTop: 10, color: '#666' }}>No media uploaded yet.</Text>
    ) : (
      <View style={{ marginTop: 10 }}>
        {media.map((m) => (
          <View key={m.id} style={styles.mediaRow}>
            <Text style={styles.mediaRowText}>
              {m.type === 'video' ? '🎬 Video' : '🖼️ Image'} — {m.url ?? ''}
            </Text>

            <TouchableOpacity
              onPress={() =>
                Alert.alert('Delete', 'Remove this media?', [
                  { text: 'Cancel', style: 'cancel' },
                  { text: 'Delete', style: 'destructive', onPress: () => deleteMedia(m.id) },
                ])
              }
              style={styles.mediaDeleteBtn}
            >
              <Text style={styles.mediaDeleteText}>Delete</Text>
            </TouchableOpacity>
          </View>
        ))}
      </View>
    )}
  </View>
)}





{existing?.id && (
  <View style={styles.mediaBlock}>
    <Text style={styles.mediaTitle}>Presentation PDF</Text>

    <BlueButton
      title={uploadingPdf ? 'Uploading PDF...' : 'Upload PDF'}
      onPress={pickAndUploadPresentationPdf}
      disabled={uploadingPdf}
    />

    {!presentationPdfUrl ? (
      <Text style={{ marginTop: 10, color: '#666' }}>No PDF uploaded yet.</Text>
    ) : (
      <View style={{ marginTop: 10 }}>
        <View style={styles.mediaRow}>
          <Text style={styles.mediaRowText}>
            📄 {presentationPdfName ?? 'presentation.pdf'}
          </Text>

          <TouchableOpacity
            onPress={() =>
              Alert.alert('Delete', 'Remove this PDF?', [
                { text: 'Cancel', style: 'cancel' },
                { text: 'Delete', style: 'destructive', onPress: deletePresentationPdf },
              ])
            }
            style={styles.mediaDeleteBtn}
          >
            <Text style={styles.mediaDeleteText}>Delete</Text>
          </TouchableOpacity>
        </View>
      </View>
    )}
  </View>
)}


      <BlueButton   title={existing ? 'Update' : 'Create'} onPress={handleSubmit} />
       <View style={{ height: 50 }} />
    </ScrollView>
    </KeyboardAvoidingView>
  );
};

const styles = StyleSheet.create({
  container: { flex: 1, padding: 16,backgroundColor: theme.colors.background },
  title: { fontSize: 22, fontWeight: 'bold', marginBottom: 20, textAlign: 'center', display: 'none'  },
  input: {
    borderWidth: 1,
    borderColor: '#ccc',
    marginBottom: 12,
    padding: 10,
    borderRadius: 6,
  },
  mediaBlock: {
  marginTop: 12,
  marginBottom: 18,
  padding: 12,
  borderWidth: 1,
  borderColor: '#ddd',
  borderRadius: 10,
  backgroundColor: '#fff',
},
mediaTitle: {
  fontSize: 16,
  fontWeight: '700',
  marginBottom: 10,
  color: '#2a1602',
},
mediaRow: {
  flexDirection: 'row',
  alignItems: 'center',
  justifyContent: 'space-between',
  paddingVertical: 8,
  borderBottomWidth: 1,
  borderBottomColor: '#eee',
},
mediaRowText: {
  flex: 1,
  marginRight: 10,
  color: '#333',
},
mediaDeleteBtn: {
  paddingHorizontal: 10,
  paddingVertical: 6,
  borderRadius: 8,
  backgroundColor: '#f8d7da',
},
mediaDeleteText: {
  color: '#842029',
  fontWeight: '700',
},
textArea: {
  minHeight: 120,
  textAlignVertical: 'top',
},

});

export default PropertyFormScreen;
