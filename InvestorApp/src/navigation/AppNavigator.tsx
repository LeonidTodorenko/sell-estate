import AdminPaymentsScreen from '../screens/AdminPaymentsScreen';
import AdminInvestmentApplicationScreen from '../screens/AdminInvestmentApplicationScreen';
// src/navigation/AppNavigator.tsx
import React from 'react';
import { NavigationContainer, DefaultTheme } from '@react-navigation/native';
import { createNativeStackNavigator, NativeStackNavigationOptions } from '@react-navigation/native-stack';

import AssistantScreen from '../screens/AssistantScreen';
import LoginScreen from '../screens/LoginScreen';
import RegisterScreen from '../screens/RegisterScreen';
import ProfileScreen from '../screens/ProfileScreen';
import InvestmentsScreen from '../screens/InvestmentsScreen';
import PropertyListScreen from '../screens/PropertyListScreen';
import BuySharesScreen from '../screens/BuySharesScreen';
import WithdrawScreen from '../screens/WithdrawScreen';
import MyPropertiesScreen from '../screens/MyPropertiesScreen';
import MyWithdrawalsScreen from '../screens/MyWithdrawalsScreen';
import AdminWithdrawalsScreen from '../screens/AdminWithdrawalsScreen';
import AdminDashboardScreen from '../screens/AdminDashboardScreen';
import AdminDemoAccountsScreen from '../screens/AdminDemoAccountsScreen';
import AdminUsersScreen from '../screens/AdminUsersScreen';
import AdminInvestmentsScreen from '../screens/AdminInvestmentsScreen';
import AdminKycScreen from '../screens/AdminKycScreen';
import AdminStatsScreen from '../screens/AdminStatsScreen';
import AdminPropertiesScreen from '../screens/AdminPropertiesScreen';
import PropertyFormScreen from '../screens/PropertyFormScreen';
import PropertyDetailScreen from '../screens/PropertyDetailScreen';
import InvestmentPlannerScreen from '../screens/InvestmentPlannerScreen';
import PropertyComparisonScreen from '../screens/PropertyComparisonScreen';
import UploadKycScreen from '../screens/UploadKycScreen';
import TopUpScreen from '../screens/TopUpScreen';
import PropertyMapScreen from '../screens/PropertyMapScreen';
import UserKycViewScreen from '../screens/UserKycViewScreen';
import AdminKycViewScreen from '../screens/AdminKycViewScreen';
import AdminKycUploadScreen from '../screens/AdminKycUploadScreen';
import EditProfileScreen from '../screens/EditProfileScreen';
import ChangePasswordScreen from '../screens/ChangePasswordScreen';
import AdminLogsScreen from '../screens/AdminLogsScreen';
import ForgotPasswordScreen from '../screens/ForgotPasswordScreen';
import ResetPasswordScreen from '../screens/ResetPasswordScreen';
import PaymentPlanScreen from '../screens/PaymentPlanScreen';
import InboxScreen from '../screens/InboxScreen';
import AdminMessagesScreen from '../screens/AdminMessagesScreen';
import ShareMarketplaceScreen from '../screens/ShareMarketplaceScreen';
import InvestmentApplicationScreen from '../screens/InvestmentApplicationScreen';
import SellMyShareScreen from '../screens/SellMySharesScreen';
import AdminSystemSettingsScreen from '../screens/AdminSystemSettingsScreen';
import TradeHistoryScreen from '../screens/TradeHistoryScreen';
import SuperUserScreen from '../screens/SuperUserScreen';
import UserTransactionsScreen from '../screens/UserTransactionsScreen';
import PersonalScreen from '../screens/PersonalScreen';
import ChatScreen from '../screens/ChatScreen';
import AdminChatScreen from '../screens/AdminChatScreen';
import MyInvestmentsScreen from '../screens/MyInvestmentsScreen';
import MyFinanceScreen from '../screens/MyFinanceScreen';
import RentHistoryScreen from '../screens/RentHistoryScreen';
import MyRentIncomeScreen from '../screens/MyRentIncomeScreen';
import MainHomeScreen from '../screens/HomeScreen';
import InviteFriendScreen from '../screens/InviteFriendScreen';
import MonthlyReportsScreen from '../screens/MonthlyReportsScreen';

import GateScreen from '../screens/GateScreen';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import BottomBar, { BOTTOM_BAR_HEIGHT } from '../components/BottomBar';
import UsersListScreen from '../screens/UsersListScreen';
import UserEditScreen from '../screens/UserEditScreen';
import AdminFinanceFlowsScreen from '../screens/AdminFinanceFlowsScreen';
import AdminFinanceMonthScreen from '../screens/AdminFinanceMonthScreen';
import StatusScreen from '../screens/StatusScreen';
import AddCardScreen from '../screens/AddCardScreen';

import AboutScreen from '../screens/AboutScreen';
import TermsScreen from '../screens/TermsScreen';
import SettingsScreen from '../screens/SettingsScreen';
import ResetNotLoggedPasswordScreen from '../screens/ResetNotLoggedPasswordScreen';
import PrivacyPolicyScreen from '../screens/PrivacyPolicyScreen';
import TermsOfUseScreen from '../screens/TermsOfUseScreen';

import HeaderMenu from '../components/HeaderMenu';
import { navigationRef } from './navigationRef';

import theme from '../constants/theme';

//import SplashScreen from '../screens/SplashScreen'; 
 //import { AuthContext } from '../contexts/AuthContext';
 //import { useLoading } from '../contexts/LoadingContext';
 
export type RootStackParamList = {
  Assistant: { question: string; propertyId?: string } | undefined;
  Login: undefined;
  Register: undefined;
  Profile: undefined;
  PrivacyPolicy: undefined;
  Investments: undefined;
  Properties: undefined;
  BuyShares: { propertyId: string; propertyName: string };
  Withdraw: undefined;
  MyProperties: undefined;
  MyWithdrawals: undefined;
  AdminPayments: undefined;
  AdminWithdrawals: undefined;
  AdminDashboards: undefined;
  AdminDemoAccounts: undefined;
  AdminUsers: undefined;
  AdminInvestments: undefined;
  AdminInvestmentApplications: undefined;
  AdminKyc: undefined;
  AdminStats: undefined;
  AdminProperties: undefined;
  PropertyForm: { property?: any } | undefined;
  PropertyDetail: { propertyId: string };
  InvestmentPlanner: { propertyId: string; name: string; totalShares?: number };
  PropertyComparison: { first?: string; second?: string } | undefined;
  UploadKyc: undefined;
  TopUp: undefined;
  PropertyMap: { latitude: number; longitude: number; title: string };
  UserKycView: { userId: string };
  AdminKycView: { userId: string };
  AdminKycUpload: { userId: string };
  EditProfile: undefined;
  ChangePassword: undefined;
  AdminLogs: undefined;
  ForgotPassword: undefined;
  ResetPassword: { token: string };
  PaymentPlan: { propertyId: string, readonly: boolean };
  Inbox: undefined;
  AdminMessages: undefined;
  ShareMarketplaces: undefined;
  InvestmentApplications: { propertyId: string };
  AdminSystemSettings: undefined;
  SellMyShares: { propertyId: string; propertyName: string };
  TradeHistory: undefined;
  SuperUser: undefined;
  UserTransactions: undefined;
  Personal: undefined;
  Chat: undefined;
  AdminChat: undefined;
  MyInvestments: undefined;
  MyFinance: undefined;
  MyRentIncome: undefined;
  Status: undefined;
  RentHistory: { propertyId: string };
  Home: undefined;
  Gate: undefined;
  Terms: undefined;
  About: undefined;
    TermsOfUse: undefined;
  ResetNotLoggedPassword: { token: string };
Settings: undefined;
   AdminFinanceFlows: undefined;
  AdminFinanceMonth: { ym: string };
  InviteFriend: undefined;
  MonthlyReports: undefined;
    UsersLists: undefined;
    AddCard: undefined;
  UserEdit: {
    id: string;
    fullName: string;
    email: string;
    userRole: number;       // 0 Investor, 1 Moderator, 2 Admin
    permissions: number;    // битовая маска флагов
  };
};

const Stack = createNativeStackNavigator<RootStackParamList>();


const MyTheme = {
  ...DefaultTheme,
  colors: {
    ...DefaultTheme.colors,
    background: theme.colors.background,
  },
};

// Роуты, где нижний бар ДОЛЖЕН БЫТЬ скрыт
const HIDE_BAR_ROUTES = new Set<string>([
  'Gate', 'Login', 'Register', 'ForgotPassword', 'ResetPassword','TermsOfUse','Terms','PrivacyPolicy',
  // все админские:
  'AdminInvestmentApplications','AdminDashboards','AdminUsers','AdminInvestments','AdminKyc','AdminStats',
  'AdminProperties','AdminWithdrawals','AdminLogs','AdminMessages',
  'AdminKycUpload','AdminSystemSettings','SuperUser','AdminChat','UsersLists','UserEdit','AdminFinanceFlows',
  'AdminDemoAccounts','AdminPayments']);


export default function AppNavigator() {

 // const navRef = React.useRef<any>(null);
  const [routeName, setRouteName] = React.useState<string | undefined>(undefined);

  const showBottomBar = routeName && !HIDE_BAR_ROUTES.has(routeName);

  const screenOptions: NativeStackNavigationOptions = {
    headerShown: true,
    // Динамически даём отступ снизу, чтобы контент не перекрывался баром
    contentStyle: { paddingBottom: showBottomBar ? BOTTOM_BAR_HEIGHT + 8 : 0 },
  };

  //  const { setLoading } = useLoading();
  //   const { state, session } = React.useContext(AuthContext);
  // const role = session?.user?.role ?? session?.user?.Role ?? 'user'; // подстрой под своё поле

  // if (state === 'loading') {
  //  // return <SplashScreen />;
  //     setLoading(true);
  // }
  // else {
  //     setLoading(false);
  // }


  return (
        <SafeAreaProvider>
      <NavigationContainer theme={MyTheme}
        linking={{prefixes:['ownersclub://'],config:{initialRouteName:'Gate',screens:{TopUp:'payments/return'}}}}
        ref={navigationRef}
        onReady={() => setRouteName(navigationRef.getCurrentRoute()?.name)}
        onStateChange={() => setRouteName(navigationRef.getCurrentRoute()?.name)}
      >
        <Stack.Navigator initialRouteName="Gate" screenOptions={screenOptions}>
        <Stack.Screen name="Gate" component={GateScreen} options={{ headerShown: false }} />
        {/* <Stack.Screen name="Login" component={LoginScreen} options={{ title: '' }} /> */}
        <Stack.Screen
            name="Login"
            component={LoginScreen}
            options={{
              headerTitle: '',
              headerTransparent: true,        // чтобы фон картинки был виден под хедером
              headerShadowVisible: false,     // без нижней полоски
              // headerStyle: { backgroundColor: 'rgba(0,0,0,0.3)' },
              headerTintColor: '#fff',        // цвет иконок/текста в хедере
             // headerRight: () => <HeaderMenu /> // // убрали меню вверху логина
            }}
          />
        <Stack.Screen name="Register" component={RegisterScreen} options={{ title: 'Create Account' }} />
        <Stack.Screen name="Assistant" component={AssistantScreen} options={{ title: 'AI Assistant' }} />
        <Stack.Screen name="Profile" component={ProfileScreen} options={{ title: 'Profile' }} />
        <Stack.Screen name="Investments" component={InvestmentsScreen} options={{ title: 'Portfolio' }} />
        <Stack.Screen name="Properties" component={PropertyListScreen} options={{ title: 'Properties' }} />
        <Stack.Screen name="BuyShares" component={BuySharesScreen} options={{ title: 'Confirm Purchase' }} />
        <Stack.Screen name="Withdraw" component={WithdrawScreen} options={{ title: 'Withdraw Funds' }} />
        <Stack.Screen name="MyProperties" component={MyPropertiesScreen} options={{ title: 'My Properties' }} />
        <Stack.Screen name="MyWithdrawals" component={MyWithdrawalsScreen} options={{ title: 'My Withdrawals' }} />
        <Stack.Screen name="AdminWithdrawals" component={AdminWithdrawalsScreen} options={{ title: 'Withdrawal Admin' }} />
        <Stack.Screen name="AdminPayments" component={AdminPaymentsScreen} options={{ title: 'Payments and Requests' }} />
        <Stack.Screen name="AdminDashboards" component={AdminDashboardScreen} options={{ title: 'Dashboard Admin' }} />
        <Stack.Screen name="AdminDemoAccounts" component={AdminDemoAccountsScreen} options={{ title: 'Admin: Demo Sandbox' }} />
        <Stack.Screen name="AdminUsers" component={AdminUsersScreen} options={{ title: 'Admin: Users' }} />
        <Stack.Screen name="AdminInvestmentApplications" component={AdminInvestmentApplicationScreen} options={{title:"Investment applications"}}/>
        <Stack.Screen name="AdminInvestments" component={AdminInvestmentsScreen} options={{ title: 'Admin: Investments' }} />
        <Stack.Screen name="AdminKyc" component={AdminKycScreen} options={{ title: 'Admin: KYC' }} />
        <Stack.Screen name="AdminStats" component={AdminStatsScreen} options={{ title: 'Admin Stats' }} />
        <Stack.Screen name="AdminProperties" component={AdminPropertiesScreen} options={{ title: 'Admin: Properties' }} />
        <Stack.Screen name="PropertyForm" component={PropertyFormScreen} options={{ title: 'Property Form' }} />
        <Stack.Screen name="PropertyComparison" component={PropertyComparisonScreen} options={{ title: 'Compare properties' }} />
        <Stack.Screen name="PropertyDetail" component={PropertyDetailScreen} options={{ title: 'Property details' }} />
        <Stack.Screen name="InvestmentPlanner" component={InvestmentPlannerScreen} options={{ title: 'Investment Planner' }} />
        <Stack.Screen name="UploadKyc" component={UploadKycScreen} options={{ title: 'Upload KYC' }} />
        <Stack.Screen name="TopUp" component={TopUpScreen} options={{ title: 'Add Funds' }} />
        <Stack.Screen name="PropertyMap" component={PropertyMapScreen} options={{ title: 'Map' }} />
        <Stack.Screen name="UserKycView" component={UserKycViewScreen} options={{ title: 'User Kyc' }} />
        <Stack.Screen name="AdminKycView" component={AdminKycViewScreen} options={{ title: 'Admin Kyc' }} />
        <Stack.Screen name="AdminKycUpload" component={AdminKycUploadScreen} options={{ title: 'Admin Kyc Upload' }} />
        <Stack.Screen name="EditProfile" component={EditProfileScreen} options={{ title: 'Edit Profile ' }} />
        <Stack.Screen name="ChangePassword" component={ChangePasswordScreen} options={{ title: 'Change Password' }} />
        <Stack.Screen name="AdminLogs" component={AdminLogsScreen} options={{ title: 'Admin Logs' }} />
        <Stack.Screen name="ForgotPassword" component={ForgotPasswordScreen} options={{ title: 'Forgot Password' }} />
        <Stack.Screen name="ResetPassword" component={ResetPasswordScreen} options={{ title: 'Reset Password' }} />
        <Stack.Screen name="PaymentPlan" component={PaymentPlanScreen} options={{ title: 'Payment Plan' }} />
        <Stack.Screen name="Inbox" component={InboxScreen} options={{ title: 'Inbox' }} />
        <Stack.Screen name="AdminMessages" component={AdminMessagesScreen} options={{ title: 'Admin Messages' }} />
        <Stack.Screen name="ShareMarketplaces" component={ShareMarketplaceScreen} options={{ title: 'Marketplace' }} />
        <Stack.Screen name="InvestmentApplications" component={InvestmentApplicationScreen} options={{ title: 'Investment Applications' }} />
        <Stack.Screen name="SellMyShares" component={SellMyShareScreen} options={{ title: 'Sell My Shares' }} />
        <Stack.Screen name="AdminSystemSettings" component={AdminSystemSettingsScreen} options={{ title: 'Admin System Settings' }} />
        <Stack.Screen name="TradeHistory" component={TradeHistoryScreen} options={{ title: 'Trade History' }} />
        <Stack.Screen name="SuperUser" component={SuperUserScreen} options={{ title: 'Super User' }} />
        <Stack.Screen name="UserTransactions" component={UserTransactionsScreen} options={{ title: 'Transactions History' }} />
        <Stack.Screen name="Personal" component={PersonalScreen} options={{ title: 'Personal' }} />
        <Stack.Screen name="Chat" component={ChatScreen} options={{ title: 'Chat', contentStyle: { paddingBottom: 0 } }} />
        <Stack.Screen name="AdminChat" component={AdminChatScreen} options={{ title: 'Chat' }} />
        <Stack.Screen name="MyInvestments" component={MyInvestmentsScreen} options={{ title: 'Stack history' }} />
        <Stack.Screen name="MyFinance" component={MyFinanceScreen} options={{ headerShown: false }} />
        <Stack.Screen name="RentHistory" component={RentHistoryScreen} options={{ title: 'Rent History ' }} />
        <Stack.Screen name="MyRentIncome" component={MyRentIncomeScreen} options={{ title: 'Rental Income ' }} />
        <Stack.Screen name="Home" component={MainHomeScreen} options={{ title: 'Home ' }} />
        <Stack.Screen name="InviteFriend" component={InviteFriendScreen} options={{ title: 'Referrals' }} />
        <Stack.Screen name="MonthlyReports" component={MonthlyReportsScreen} options={{ title: 'Monthly Reports' }} />
        <Stack.Screen name="UserEdit" component={UserEditScreen} options={{ title: 'User Edit' }} />
         <Stack.Screen name="UsersLists" component={UsersListScreen} options={{ title: 'Users List' }} />
         <Stack.Screen name="AdminFinanceFlows" component={AdminFinanceFlowsScreen} options={{ title: 'Finance Flows' }} />
          <Stack.Screen name="AdminFinanceMonth" component={AdminFinanceMonthScreen} options={{ title: 'Finance Month' }} />
          <Stack.Screen name="Status" component={StatusScreen} options={{ title: 'Club status' }} />
          <Stack.Screen name="AddCard" component={AddCardScreen} options={{ title: 'Add Card ' }} />
           <Stack.Screen name="About" component={AboutScreen} options={{ title: 'About App ' }} />
            <Stack.Screen name="Terms" component={TermsScreen} options={{ title: 'Terms of Service' }} />
            <Stack.Screen name="Settings" component={SettingsScreen} options={{ title: 'Settings ' }} />
            <Stack.Screen name="PrivacyPolicy" component={PrivacyPolicyScreen} options={{ title: 'Privacy Policy ' }} />
            <Stack.Screen name="TermsOfUse" component={TermsOfUseScreen} options={{ title: 'Terms Of Use ' }} />
              <Stack.Screen name="ResetNotLoggedPassword" component={ResetNotLoggedPasswordScreen} options={{ title: 'Reset Password ' }} />
        </Stack.Navigator>

        {/* НИЖНИЙ БАР только для «пользовательских» экранов */}
        {showBottomBar && <BottomBar />}
      </NavigationContainer>
    </SafeAreaProvider>
    
 
  


    // <NavigationContainer>
       
    //   <Stack.Navigator initialRouteName="Gate">
    //      <Stack.Screen name="Gate" component={GateScreen} options={{ headerShown: false }} />

    //     <Stack.Screen name="Login" component={LoginScreen} options={{ title: 'Enter' }} />
    //     <Stack.Screen name="Register" component={RegisterScreen} options={{ title: 'Register' }} />
    //     <Stack.Screen name="Profile" component={ProfileScreen} options={{ title: 'Account' }} />
    //     <Stack.Screen name="Investments" component={InvestmentsScreen} options={{ title: 'Stake' }} />
    //     <Stack.Screen name="Properties" component={PropertyListScreen} options={{ title: 'Properties' }} />
    //     <Stack.Screen name="BuyShares" component={BuySharesScreen} options={{ title: 'Buy Shares' }} />
    //     <Stack.Screen name="Withdraw" component={WithdrawScreen} options={{ title: 'Withdraw Funds' }} />
    //     <Stack.Screen name="MyProperties" component={MyPropertiesScreen} options={{ title: 'My Properties' }} />
    //     <Stack.Screen name="MyWithdrawals" component={MyWithdrawalsScreen} options={{ title: 'My Withdrawals' }} />
    //     <Stack.Screen name="AdminWithdrawals" component={AdminWithdrawalsScreen} options={{ title: 'Withdrawal Admin' }} />
    //     <Stack.Screen name="AdminDashboards" component={AdminDashboardScreen} options={{ title: 'Dashboard Admin' }} />
    //     <Stack.Screen name="AdminUsers" component={AdminUsersScreen} options={{ title: 'Admin: Users' }} />
    //     <Stack.Screen name="AdminInvestments" component={AdminInvestmentsScreen} options={{ title: 'Admin: Investments' }} />
    //     <Stack.Screen name="AdminKyc" component={AdminKycScreen} options={{ title: 'Admin: KYC' }} />
    //     <Stack.Screen name="AdminStats" component={AdminStatsScreen} options={{ title: 'Admin Stats' }} />
    //     <Stack.Screen name="AdminProperties" component={AdminPropertiesScreen} options={{ title: 'Admin: Properties' }} />
    //     <Stack.Screen name="PropertyForm" component={PropertyFormScreen} options={{ title: 'Property Form' }} />
    //     <Stack.Screen name="PropertyDetail" component={PropertyDetailScreen} options={{ title: 'Property details' }} />
    //     <Stack.Screen name="UploadKyc" component={UploadKycScreen} options={{ title: 'Upload KYC' }} />
    //     <Stack.Screen name="TopUp" component={TopUpScreen} options={{ title: 'Top Up Balance' }} />
    //     <Stack.Screen name="PropertyMap" component={PropertyMapScreen} options={{ title: 'Map' }} />
    //     <Stack.Screen name="UserKycView" component={UserKycViewScreen} options={{ title: 'User Kyc' }} />
    //     <Stack.Screen name="AdminKycUpload" component={AdminKycUploadScreen} options={{ title: 'Admin Kyc Upload' }} />
    //     <Stack.Screen name="EditProfile" component={EditProfileScreen} options={{ title: 'Edit Profile ' }} />
    //     <Stack.Screen name="ChangePassword" component={ChangePasswordScreen} options={{ title: 'Change Password' }} />
    //     <Stack.Screen name="AdminLogs" component={AdminLogsScreen} options={{ title: 'Admin Logs' }} />
    //     <Stack.Screen name="ForgotPassword" component={ForgotPasswordScreen} options={{ title: 'Forgot Password' }} />
    //     <Stack.Screen name="ResetPassword" component={ResetPasswordScreen} options={{ title: 'Reset Password' }} />
    //     <Stack.Screen name="PaymentPlan" component={PaymentPlanScreen} options={{ title: 'Payment Plan' }} />
    //     <Stack.Screen name="Inbox" component={InboxScreen} options={{ title: 'Inbox' }} />
    //     <Stack.Screen name="AdminMessages" component={AdminMessagesScreen} options={{ title: 'Admin Messages' }} />
    //     <Stack.Screen name="ShareMarketplaces" component={ShareMarketplaceScreen} options={{ title: 'Share Market' }} />
    //     <Stack.Screen name="InvestmentApplications" component={InvestmentApplicationScreen} options={{ title: 'Investment Applications' }} />
    //     <Stack.Screen name="SellMyShares" component={SellMyShareScreen} options={{ title: 'Sell My Shares' }} />
    //     <Stack.Screen name="AdminSystemSettings" component={AdminSystemSettingsScreen} options={{ title: 'Admin System Settings' }} />
    //     <Stack.Screen name="TradeHistory" component={TradeHistoryScreen} options={{ title: 'Trade History' }} />
    //     <Stack.Screen name="SuperUser" component={SuperUserScreen} options={{ title: 'Super User' }} />
    //     <Stack.Screen name="UserTransactions" component={UserTransactionsScreen} options={{ title: 'Transactions' }} />
    //     <Stack.Screen name="Personal" component={PersonalScreen} options={{ title: 'Personal' }} />
    //     <Stack.Screen name="Chat" component={ChatScreen} options={{ title: 'Chat' }} />
    //     <Stack.Screen name="AdminChat" component={AdminChatScreen} options={{ title: 'Chat' }} />
    //     <Stack.Screen name="MyInvestments" component={MyInvestmentsScreen} options={{ title: 'Stack history' }} />
    //     <Stack.Screen name="MyFinance" component={MyFinanceScreen} options={{ title: 'My Finance' }} />
    //     <Stack.Screen name="RentHistory" component={RentHistoryScreen} options={{ title: 'Rent History ' }} />
    //     <Stack.Screen name="MyRentIncome" component={MyRentIncomeScreen} options={{ title: 'Rental Income ' }} />
    //     <Stack.Screen name="Home" component={MainHomeScreen} options={{ title: 'Home ' }} />
    //   </Stack.Navigator>
    // </NavigationContainer>
  );
}

  {/* <Stack.Navigator screenOptions={{ headerShown: true }}>
        {state !== 'signedIn' ? (
          // ------ Гость: только аутентификация ------
          <>
            <Stack.Screen name="Login" component={LoginScreen} options={{ title: 'Enter' }} />
            <Stack.Screen name="Register" component={RegisterScreen} options={{ title: 'Register' }} />
            <Stack.Screen name="ForgotPassword" component={ForgotPasswordScreen} options={{ title: 'Forgot Password' }} />
            <Stack.Screen name="ResetPassword" component={ResetPasswordScreen} options={{ title: 'Reset Password' }} />
          </>
        ) : (
          // ------ Авторизован: основной стек ------
          <>
            Стартовый экран: по роли  
            {role === 'admin' ? (
              <Stack.Screen name="AdminDashboards" component={AdminDashboardScreen} options={{ title: 'Dashboard Admin' }} />
            ) : (
              <Stack.Screen name="Home" component={MainHomeScreen} options={{ title: 'Home' }} />
            )}

            
            <Stack.Screen name="Profile" component={ProfileScreen} options={{ title: 'Account' }} />
            <Stack.Screen name="Investments" component={InvestmentsScreen} options={{ title: 'Stake' }} />
            <Stack.Screen name="Properties" component={PropertyListScreen} options={{ title: 'Properties' }} />
            <Stack.Screen name="BuyShares" component={BuySharesScreen} options={{ title: 'Buy Shares' }} />
            <Stack.Screen name="Withdraw" component={WithdrawScreen} options={{ title: 'Withdraw Funds' }} />
         
          </>
        )}
      </Stack.Navigator> */}


     

      
