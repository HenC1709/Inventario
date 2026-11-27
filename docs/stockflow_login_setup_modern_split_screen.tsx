import React, { useState, useMemo } from 'react';
import {
  User,
  Lock,
  Eye,
  EyeOff,
  ArrowRight,
  ShieldCheck,
  CheckCircle2,
  AlertCircle,
  LogOut,
  Sparkles,
  BadgeCheck,
  PackageCheck,
  X,
  Minus,
  Coins,
  ArrowLeftRight,
  Info,
  Award,
  HeartHandshake
} from 'lucide-react';

const CURRENCIES = [
  { code: 'COP', symbol: '$', name: 'Peso Colombiano' },
  { code: 'USD', symbol: '$', name: 'Dólar Estadounidense' },
  { code: 'EUR', symbol: '€', name: 'Euro' }
];

/**
 * StockFlow — Modern 2026 Desktop Auth & Initial Installer Setup Prototype
 * Preserves StockFlow's exact color tokens (#F9F7F4 pearl, #1E4E79 cool-600, #C86D44 warm-500, #D1FAE5 emerald)
 * with single/dual currency configuration, license footer, and admin-managed employee login.
 */
export default function App() {
  // Mode switcher to preview both screens in real time: 'setup' | 'login'
  const [mode, setMode] = useState('setup');

  // Form states for Initial Administrator Setup (Installer / First Run)
  const [setupUsername, setSetupUsername] = useState('');
  const [setupDisplayName, setSetupDisplayName] = useState('');
  const [setupPassword, setSetupPassword] = useState('');
  const [setupConfirm, setSetupConfirm] = useState('');
  const [showSetupPass, setShowSetupPass] = useState(false);
  const [showSetupConfirm, setShowSetupConfirm] = useState(false);

  // Currency configuration states (1 currency vs 2 simultaneous currencies)
  const [currencyCount, setCurrencyCount] = useState(1); // 1 | 2
  const [primaryCurrency, setPrimaryCurrency] = useState('COP');
  const [secondaryCurrency, setSecondaryCurrency] = useState('USD');

  // Form states for Standard Login (Employees & Admin)
  const [loginUsername, setLoginUsername] = useState('admin');
  const [loginPassword, setLoginPassword] = useState('');
  const [showLoginPass, setShowLoginPass] = useState(false);
  const [rememberSession, setRememberSession] = useState(true);

  // Feedback / Toast banner state
  const [feedback, setFeedback] = useState(null); // { type: 'error' | 'success', message: string }

  // Ensure secondary currency is always distinct from primary currency
  const availableSecondaryCurrencies = useMemo(
    () => CURRENCIES.filter((c) => c.code !== primaryCurrency),
    [primaryCurrency]
  );

  const handlePrimaryCurrencyChange = (code) => {
    setPrimaryCurrency(code);
    if (secondaryCurrency === code) {
      const next = CURRENCIES.find((c) => c.code !== code);
      if (next) setSecondaryCurrency(next.code);
    }
  };

  // Sample exchange rate preview for dual currency mode
  const exchangeRatePreview = useMemo(() => {
    const pair = `${primaryCurrency}-${secondaryCurrency}`;
    const rates = {
      'COP-USD': '1 USD ≈ 4,180 COP',
      'USD-COP': '1 USD ≈ 4,180 COP',
      'COP-EUR': '1 EUR ≈ 4,520 COP',
      'EUR-COP': '1 EUR ≈ 4,520 COP',
      'USD-EUR': '1 EUR ≈ 1.08 USD',
      'EUR-USD': '1 EUR ≈ 1.08 USD'
    };
    return rates[pair] || 'Tasa diaria sincronizable en Ajustes';
  }, [primaryCurrency, secondaryCurrency]);

  // Real-time validation metrics (using corrected < 6 rule)
  const passwordMetrics = useMemo(() => {
    const len = setupPassword.length;
    const hasMinLength = len >= 6;
    const hasNumber = /\d/.test(setupPassword);
    const hasUpperOrSymbol = /[A-Z!@#$%^&*._-]/.test(setupPassword);

    let score = 0;
    if (len > 0) score += 1;
    if (hasMinLength) score += 1;
    if (hasMinLength && hasNumber) score += 1;
    if (hasMinLength && hasNumber && hasUpperOrSymbol) score += 1;

    const color =
      score <= 1
        ? '#DC2626'
        : score === 2
        ? '#C86D44'
        : score === 3
        ? '#1E4E79'
        : '#059669';

    return {
      len,
      hasMinLength,
      score,
      color,
      passwordsMatch: setupConfirm.length > 0 && setupPassword === setupConfirm,
      passwordsMismatch: setupConfirm.length > 0 && setupPassword !== setupConfirm
    };
  }, [setupPassword, setupConfirm]);

  const switchMode = (targetMode) => {
    setMode(targetMode);
    setFeedback(null);
  };

  const handleSetupSubmit = (e) => {
    e.preventDefault();
    setFeedback(null);

    const trimmedUser = setupUsername.trim();
    if (!trimmedUser || !/^[A-Za-z0-9._-]{3,30}$/.test(trimmedUser)) {
      setFeedback({
        type: 'error',
        message:
          'El usuario debe tener entre 3 y 30 caracteres (letras, números, punto, guion o guion bajo).'
      });
      return;
    }

    if (!setupDisplayName.trim()) {
      setFeedback({
        type: 'error',
        message: 'El nombre a mostrar es obligatorio.'
      });
      return;
    }

    // Corrected rule: strictly < 6 fails, 6 or more passes
    if (!setupPassword || setupPassword.length < 6) {
      setFeedback({
        type: 'error',
        message: 'La contraseña debe tener al menos 6 caracteres.'
      });
      return;
    }

    if (setupPassword !== setupConfirm) {
      setFeedback({
        type: 'error',
        message: 'Las contraseñas no coinciden. Verifica ambos campos.'
      });
      return;
    }

    const currencySummary =
      currencyCount === 1
        ? `Moneda principal: ${primaryCurrency}`
        : `Modo Bimoneda: ${primaryCurrency} + ${secondaryCurrency}`;

    setFeedback({
      type: 'success',
      message: `¡Instalación lista! Administrador "${setupDisplayName.trim()}" creado (${currencySummary}).`
    });
  };

  const handleLoginSubmit = (e) => {
    e.preventDefault();
    setFeedback(null);

    if (!loginUsername.trim()) {
      setFeedback({
        type: 'error',
        message: 'Ingresa tu nombre de usuario asignado para continuar.'
      });
      return;
    }

    if (!loginPassword || loginPassword.length < 6) {
      setFeedback({
        type: 'error',
        message: 'Usuario o contraseña incorrectos (mínimo 6 caracteres).'
      });
      return;
    }

    setFeedback({
      type: 'success',
      message: `Sesión iniciada como @${loginUsername.trim()}. Abriendo espacio de trabajo...`
    });
  };

  return (
    <div
      className="min-h-screen w-full flex flex-col items-center justify-center p-4 sm:p-6 select-none"
      style={{
        background: 'radial-gradient(circle at top left, #FDFCFB 0%, #F3EFEA 55%, #EAE4DC 100%)',
        fontFamily: "'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif",
        color: '#1C1917'
      }}
    >
      {/* Subtle Preview Helper Bar above the WPF Window */}
      <div className="w-full max-w-[960px] mb-3 flex flex-wrap items-center justify-between gap-2 px-1">
        <div className="flex items-center gap-2 text-xs font-medium" style={{ color: '#78716C' }}>
          <span
            className="inline-block w-2 h-2 rounded-full"
            style={{ backgroundColor: '#C86D44' }}
          />
          <span>Vista previa de ventana WPF · Diseño moderno StockFlow</span>
        </div>

        {/* Interactive Mode Switcher to inspect both states */}
        <div
          className="inline-flex items-center p-1 rounded-xl border shadow-2xs"
          style={{ backgroundColor: '#FFFFFF', borderColor: '#E5DFD7' }}
        >
          <button
            type="button"
            onClick={() => switchMode('setup')}
            className="px-3 py-1.5 rounded-lg text-xs font-semibold transition-all cursor-pointer"
            style={
              mode === 'setup'
                ? { backgroundColor: '#1E4E79', color: '#FFFFFF' }
                : { color: '#44403C' }
            }
          >
            1. Configuración Inicial (Instalación / Admin)
          </button>
          <button
            type="button"
            onClick={() => switchMode('login')}
            className="px-3 py-1.5 rounded-lg text-xs font-semibold transition-all cursor-pointer"
            style={
              mode === 'login'
                ? { backgroundColor: '#1E4E79', color: '#FFFFFF' }
                : { color: '#44403C' }
            }
          >
            2. Iniciar Sesión (Empleados / Admin)
          </button>
        </div>
      </div>

      {/* =================================================================== */}
      {/* DESKTOP APPLICATION WINDOW FRAME (WPF WindowChrome Simulation)      */}
      {/* =================================================================== */}
      <div
        className="w-full max-w-[960px] rounded-2xl overflow-hidden flex flex-col transition-all duration-300"
        style={{
          backgroundColor: '#FFFFFF',
          border: '1px solid #E5DFD7',
          boxShadow:
            '0 24px 60px -15px rgba(28, 25, 23, 0.14), 0 8px 20px -8px rgba(30, 78, 121, 0.08)'
        }}
      >
        {/* Custom Minimalist Desktop Title Bar */}
        <div
          className="h-10 px-4 flex items-center justify-between border-b"
          style={{
            backgroundColor: '#FCFBF9',
            borderColor: '#F2EEE9'
          }}
        >
          <div className="flex items-center gap-2.5">
            {/* Mini StockFlow Brand Icon */}
            <div
              className="w-5 h-5 rounded-md flex items-center justify-center shadow-2xs"
              style={{ backgroundColor: '#1E4E79' }}
            >
              <PackageCheck className="w-3.5 h-3.5 text-white" strokeWidth={2.3} />
            </div>
            <span className="text-xs font-semibold tracking-tight" style={{ color: '#44403C' }}>
              StockFlow — {mode === 'setup' ? 'Asistente de Instalación' : 'Control de Acceso'}
            </span>
            <span
              className="hidden sm:inline-flex items-center px-2 py-0.5 rounded-full text-[10px] font-semibold"
              style={{ backgroundColor: '#FDE8D8', color: '#843E20', border: '1px solid #F9D1B3' }}
            >
              Edición Comercial
            </span>
          </div>

          {/* Native-style Window Controls */}
          <div className="flex items-center gap-1">
            <button
              type="button"
              title="Minimizar"
              className="w-7 h-7 rounded-lg flex items-center justify-center transition-colors hover:bg-stone-100 cursor-pointer"
              style={{ color: '#78716C' }}
            >
              <Minus className="w-3.5 h-3.5" />
            </button>
            <button
              type="button"
              title="Cerrar aplicación"
              onClick={() =>
                setFeedback({
                  type: 'error',
                  message: 'Acción de ventana: Cerrar aplicación (Application.Current.Shutdown).'
                })
              }
              className="w-7 h-7 rounded-lg flex items-center justify-center transition-colors hover:bg-red-50 hover:text-red-600 cursor-pointer"
              style={{ color: '#78716C' }}
            >
              <X className="w-3.5 h-3.5" />
            </button>
          </div>
        </div>

        {/* ================================================================= */}
        {/* MAIN SPLIT-SCREEN BODY                                            */}
        {/* ================================================================= */}
        <div className="grid grid-cols-1 md:grid-cols-12 min-h-[590px]">
          {/* --------------------------------------------------------------- */}
          {/* LEFT PANEL: BRANDING, WELCOME GREETING & LICENSE FOOTER         */}
          {/* --------------------------------------------------------------- */}
          <div
            className="md:col-span-5 relative p-7 sm:p-8 flex flex-col justify-between overflow-hidden text-white"
            style={{
              background: 'linear-gradient(155deg, #163B5C 0%, #1E4E79 58%, #13324F 100%)'
            }}
          >
            {/* Ambient Decorative Glows (Terracotta & Cool Light) */}
            <div
              className="absolute -top-20 -right-20 w-64 h-64 rounded-full pointer-events-none opacity-25 blur-2xl"
              style={{ backgroundColor: '#C86D44' }}
            />
            <div
              className="absolute -bottom-24 -left-16 w-72 h-72 rounded-full pointer-events-none opacity-20 blur-2xl"
              style={{ backgroundColor: '#DCE8F3' }}
            />

            {/* Subtle Architectural Grid Pattern */}
            <div
              className="absolute inset-0 opacity-[0.06] pointer-events-none"
              style={{
                backgroundImage:
                  'radial-gradient(#FFFFFF 1px, transparent 1px), radial-gradient(#FFFFFF 1px, #163B5C 1px)',
                backgroundSize: '24px 24px',
                backgroundPosition: '0 0, 12px 12px'
              }}
            />

            {/* Top Brand Identity */}
            <div className="relative z-10">
              <div className="flex items-center gap-3 mb-7">
                <div
                  className="w-11 h-11 rounded-xl flex items-center justify-center shadow-lg border"
                  style={{
                    backgroundColor: 'rgba(255, 255, 255, 0.12)',
                    borderColor: 'rgba(255, 255, 255, 0.2)',
                    backdropFilter: 'blur(8px)'
                  }}
                >
                  <PackageCheck className="w-6 h-6 text-white" strokeWidth={2.2} />
                </div>
                <div>
                  <div className="flex items-center gap-2">
                    <span className="text-xl font-bold tracking-tight text-white">StockFlow</span>
                    <span
                      className="w-2 h-2 rounded-full"
                      style={{ backgroundColor: '#C86D44' }}
                    />
                  </div>
                  <p className="text-xs font-medium" style={{ color: '#BDD3E8' }}>
                    Gestión Comercial & Almacén
                  </p>
                </div>
              </div>

              <h1 className="text-2xl sm:text-[26px] font-bold leading-snug tracking-tight text-white mb-3">
                Control inteligente de inventario, ventas y proveedores.
              </h1>
              <p className="text-sm leading-relaxed" style={{ color: '#DCE8F3' }}>
                Opera tu catálogo, controla alertas de reposición y emite comprobantes al instante
                con precisión operativa.
              </p>
            </div>

            {/* Middle Welcome Greeting Card (Adapts to Setup vs Login) */}
            <div className="relative z-10 my-6">
              <div
                className="rounded-2xl p-4 sm:p-5 border shadow-lg transition-all duration-300"
                style={{
                  backgroundColor: 'rgba(255, 255, 255, 0.09)',
                  borderColor: 'rgba(255, 255, 255, 0.18)',
                  backdropFilter: 'blur(12px)'
                }}
              >
                <div className="flex items-center gap-2.5 mb-2.5">
                  <div
                    className="w-7 h-7 rounded-lg flex items-center justify-center"
                    style={{ backgroundColor: 'rgba(200, 109, 68, 0.28)' }}
                  >
                    <HeartHandshake className="w-4 h-4" style={{ color: '#F9D1B3' }} />
                  </div>
                  <span
                    className="text-xs font-bold uppercase tracking-wider"
                    style={{ color: '#F9D1B3' }}
                  >
                    {mode === 'setup' ? '¡Bienvenido a StockFlow!' : '¡Bienvenido de nuevo!'}
                  </span>
                </div>

                <p className="text-xs sm:text-[13px] leading-relaxed text-white/95">
                  {mode === 'setup'
                    ? 'Configura tu cuenta maestra de administrador y define la moneda de tu negocio para tomar el control total de tu inventario y ventas desde el primer día.'
                    : 'Inicia sesión con las credenciales asignadas por tu administrador para registrar ventas, consultar existencias y gestionar operaciones.'}
                </p>
              </div>
            </div>

            {/* Bottom Copyright & License Owner Footer */}
            <div
              className="relative z-10 pt-3.5 border-t flex flex-col gap-1.5"
              style={{ borderColor: 'rgba(255, 255, 255, 0.14)' }}
            >
              <div className="flex items-center gap-2">
                <Award className="w-4 h-4 shrink-0" style={{ color: '#F9D1B3' }} />
                <span className="text-xs font-semibold text-white">
                  © 2026 StockFlow · Licencia registrada a nombre de Henry
                </span>
              </div>
              <span className="text-[11px] pl-6" style={{ color: '#BDD3E8' }}>
                Software autorizado para uso comercial · Todos los derechos reservados
              </span>
            </div>
          </div>

          {/* --------------------------------------------------------------- */}
          {/* RIGHT PANEL: CLEAN MODERN FORM SURFACE (7 cols ~ 58%)           */}
          {/* --------------------------------------------------------------- */}
          <div
            className="md:col-span-7 p-6 sm:p-9 flex flex-col justify-between"
            style={{ backgroundColor: '#F9F7F4' }}
          >
            <div className="max-w-[440px] w-full mx-auto my-auto">
              {/* Top Mode Pill Badge */}
              <div className="flex items-center justify-between mb-4">
                <span
                  className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-semibold border"
                  style={
                    mode === 'setup'
                      ? {
                          backgroundColor: '#FDE8D8',
                          borderColor: '#F9D1B3',
                          color: '#843E20'
                        }
                      : {
                          backgroundColor: '#EFF5FA',
                          borderColor: '#BDD3E8',
                          color: '#163B5C'
                        }
                  }
                >
                  {mode === 'setup' ? (
                    <>
                      <Sparkles className="w-3.5 h-3.5" style={{ color: '#C86D44' }} />
                      Instalación · Cuenta Maestra de Administrador
                    </>
                  ) : (
                    <>
                      <BadgeCheck className="w-3.5 h-3.5" style={{ color: '#1E4E79' }} />
                      Acceso de Empleados y Administrador
                    </>
                  )}
                </span>

                <button
                  type="button"
                  onClick={() => switchMode(mode === 'setup' ? 'login' : 'setup')}
                  className="text-xs font-semibold transition-colors hover:underline cursor-pointer"
                  style={{ color: '#1E4E79' }}
                >
                  {mode === 'setup' ? 'Ir a Iniciar Sesión →' : '← Ver Instalación'}
                </button>
              </div>

              {/* Header */}
              <div className="mb-5">
                <h2
                  className="text-2xl font-bold tracking-tight mb-1"
                  style={{ color: '#1C1917' }}
                >
                  {mode === 'setup' ? 'Configuración inicial' : 'Iniciar sesión'}
                </h2>
                <p className="text-xs sm:text-sm leading-relaxed" style={{ color: '#78716C' }}>
                  {mode === 'setup'
                    ? 'Crea el usuario principal del administrador (podrás registrar empleados más adelante desde el panel).'
                    : 'Ingresa tu usuario y contraseña para acceder al sistema.'}
                </p>
              </div>

              {/* Validation / Status Alert Banner */}
              {feedback && (
                <div
                  className="mb-4 p-3 rounded-xl border flex items-start gap-2.5 text-xs font-medium transition-all"
                  style={
                    feedback.type === 'error'
                      ? {
                          backgroundColor: '#FEE2E2',
                          borderColor: '#FECACA',
                          color: '#B91C1C'
                        }
                      : {
                          backgroundColor: '#D1FAE5',
                          borderColor: '#A7F3D0',
                          color: '#065F46'
                        }
                  }
                >
                  {feedback.type === 'error' ? (
                    <AlertCircle className="w-4 h-4 shrink-0 mt-0.5" />
                  ) : (
                    <CheckCircle2 className="w-4 h-4 shrink-0 mt-0.5" />
                  )}
                  <span className="leading-relaxed">{feedback.message}</span>
                </div>
              )}

              {/* ============================================================= */}
              {/* FORM 1: INITIAL ADMINISTRATOR SETUP (INSTALLER WIZARD)        */}
              {/* ============================================================= */}
              {mode === 'setup' ? (
                <form onSubmit={handleSetupSubmit} className="space-y-3.5" noValidate>
                  {/* Two-column compact row for Admin Username & Display Name */}
                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                    <div>
                      <label
                        htmlFor="setup-user"
                        className="block text-xs font-semibold mb-1"
                        style={{ color: '#44403C' }}
                      >
                        Usuario Administrador
                      </label>
                      <div className="relative">
                        <User
                          className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 pointer-events-none"
                          style={{ color: '#78716C' }}
                        />
                        <input
                          id="setup-user"
                          type="text"
                          value={setupUsername}
                          onChange={(e) => setSetupUsername(e.target.value)}
                          placeholder="Ej. admin"
                          className="w-full h-[40px] pl-9 pr-3 rounded-xl text-sm bg-white border outline-none transition-all placeholder:text-stone-400 focus:ring-3"
                          style={{
                            borderColor: '#E5DFD7',
                            color: '#1C1917',
                            '--tw-ring-color': 'rgba(30, 78, 121, 0.16)'
                          }}
                          onFocus={(e) => (e.target.style.borderColor = '#1E4E79')}
                          onBlur={(e) => (e.target.style.borderColor = '#E5DFD7')}
                        />
                      </div>
                    </div>

                    <div>
                      <label
                        htmlFor="setup-display"
                        className="block text-xs font-semibold mb-1"
                        style={{ color: '#44403C' }}
                      >
                        Nombre a mostrar
                      </label>
                      <div className="relative">
                        <BadgeCheck
                          className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 pointer-events-none"
                          style={{ color: '#78716C' }}
                        />
                        <input
                          id="setup-display"
                          type="text"
                          value={setupDisplayName}
                          onChange={(e) => setSetupDisplayName(e.target.value)}
                          placeholder="Ej. Henry"
                          className="w-full h-[40px] pl-9 pr-3 rounded-xl text-sm bg-white border outline-none transition-all placeholder:text-stone-400 focus:ring-3"
                          style={{
                            borderColor: '#E5DFD7',
                            color: '#1C1917',
                            '--tw-ring-color': 'rgba(30, 78, 121, 0.16)'
                          }}
                          onFocus={(e) => (e.target.style.borderColor = '#1E4E79')}
                          onBlur={(e) => (e.target.style.borderColor = '#E5DFD7')}
                        />
                      </div>
                    </div>
                  </div>

                  {/* Currency Configuration Section (1 or 2 simultaneous currencies) */}
                  <div
                    className="p-3.5 rounded-2xl border bg-white space-y-3"
                    style={{ borderColor: '#E5DFD7' }}
                  >
                    <div className="flex items-center justify-between">
                      <div className="flex items-center gap-1.5">
                        <Coins className="w-4 h-4" style={{ color: '#C86D44' }} />
                        <span className="text-xs font-bold" style={{ color: '#1C1917' }}>
                          Configuración de Moneda
                        </span>
                      </div>
                      <span
                        className="text-[11px] font-semibold px-2 py-0.5 rounded-full"
                        style={{ backgroundColor: '#EFF5FA', color: '#1E4E79' }}
                      >
                        {currencyCount === 1 ? 'Moneda única' : 'Bimoneda activa'}
                      </span>
                    </div>

                    {/* Toggle: 1 Currency vs 2 Simultaneous Currencies */}
                    <div className="grid grid-cols-2 gap-2">
                      <button
                        type="button"
                        onClick={() => setCurrencyCount(1)}
                        className="py-2 px-3 rounded-xl border text-left transition-all cursor-pointer flex items-center justify-between"
                        style={
                          currencyCount === 1
                            ? {
                                backgroundColor: '#EFF5FA',
                                borderColor: '#1E4E79',
                                color: '#163B5C'
                              }
                            : {
                                backgroundColor: '#FCFBF9',
                                borderColor: '#E5DFD7',
                                color: '#44403C'
                              }
                        }
                      >
                        <div>
                          <div className="text-xs font-bold">1 Moneda</div>
                          <div className="text-[10px]" style={{ color: '#78716C' }}>
                            Solo moneda principal
                          </div>
                        </div>
                        <span
                          className="w-3.5 h-3.5 rounded-full border flex items-center justify-center"
                          style={{
                            borderColor: currencyCount === 1 ? '#1E4E79' : '#CBD5E1'
                          }}
                        >
                          {currencyCount === 1 && (
                            <span
                              className="w-2 h-2 rounded-full"
                              style={{ backgroundColor: '#1E4E79' }}
                            />
                          )}
                        </span>
                      </button>

                      <button
                        type="button"
                        onClick={() => setCurrencyCount(2)}
                        className="py-2 px-3 rounded-xl border text-left transition-all cursor-pointer flex items-center justify-between"
                        style={
                          currencyCount === 2
                            ? {
                                backgroundColor: '#FDE8D8',
                                borderColor: '#C86D44',
                                color: '#843E20'
                              }
                            : {
                                backgroundColor: '#FCFBF9',
                                borderColor: '#E5DFD7',
                                color: '#44403C'
                              }
                        }
                      >
                        <div>
                          <div className="text-xs font-bold">2 Monedas</div>
                          <div className="text-[10px]" style={{ color: '#78716C' }}>
                            Dual / Bimoneda
                          </div>
                        </div>
                        <span
                          className="w-3.5 h-3.5 rounded-full border flex items-center justify-center"
                          style={{
                            borderColor: currencyCount === 2 ? '#C86D44' : '#CBD5E1'
                          }}
                        >
                          {currencyCount === 2 && (
                            <span
                              className="w-2 h-2 rounded-full"
                              style={{ backgroundColor: '#C86D44' }}
                            />
                          )}
                        </span>
                      </button>
                    </div>

                    {/* Primary Currency Selector Pills */}
                    <div>
                      <span
                        className="block text-[11px] font-semibold mb-1.5"
                        style={{ color: '#78716C' }}
                      >
                        Moneda Principal
                      </span>
                      <div className="grid grid-cols-3 gap-2">
                        {CURRENCIES.map((curr) => {
                          const selected = primaryCurrency === curr.code;
                          return (
                            <button
                              key={curr.code}
                              type="button"
                              onClick={() => handlePrimaryCurrencyChange(curr.code)}
                              className="py-1.5 px-2.5 rounded-lg border text-xs font-semibold transition-all cursor-pointer flex items-center justify-center gap-1.5"
                              style={
                                selected
                                  ? {
                                      backgroundColor: '#1E4E79',
                                      borderColor: '#1E4E79',
                                      color: '#FFFFFF'
                                    }
                                  : {
                                      backgroundColor: '#F9F7F4',
                                      borderColor: '#E5DFD7',
                                      color: '#44403C'
                                    }
                              }
                            >
                              <span>{curr.code}</span>
                              <span className="opacity-80">({curr.symbol})</span>
                            </button>
                          );
                        })}
                      </div>
                    </div>

                    {/* Secondary Currency Selector (Revealed when 2 currencies are active) */}
                    {currencyCount === 2 && (
                      <div
                        className="pt-2.5 border-t space-y-2 transition-all"
                        style={{ borderColor: '#F2EEE9' }}
                      >
                        <div className="flex items-center justify-between">
                          <span
                            className="text-[11px] font-semibold"
                            style={{ color: '#843E20' }}
                          >
                            Moneda Secundaria (Simultánea)
                          </span>
                          <span
                            className="inline-flex items-center gap-1 text-[10px] font-semibold px-2 py-0.5 rounded-md"
                            style={{ backgroundColor: '#FDE8D8', color: '#843E20' }}
                          >
                            <ArrowLeftRight className="w-3 h-3" />
                            {exchangeRatePreview}
                          </span>
                        </div>

                        <div className="grid grid-cols-2 gap-2">
                          {availableSecondaryCurrencies.map((curr) => {
                            const selected = secondaryCurrency === curr.code;
                            return (
                              <button
                                key={curr.code}
                                type="button"
                                onClick={() => setSecondaryCurrency(curr.code)}
                                className="py-1.5 px-3 rounded-lg border text-xs font-semibold transition-all cursor-pointer flex items-center justify-center gap-1.5"
                                style={
                                  selected
                                    ? {
                                        backgroundColor: '#C86D44',
                                        borderColor: '#C86D44',
                                        color: '#FFFFFF'
                                      }
                                    : {
                                        backgroundColor: '#F9F7F4',
                                        borderColor: '#E5DFD7',
                                        color: '#44403C'
                                      }
                                }
                              >
                                <span>
                                  {curr.code} ({curr.symbol})
                                </span>
                                <span className="text-[10px] opacity-85 truncate">
                                  · {curr.name.split(' ')[0]}
                                </span>
                              </button>
                            );
                          })}
                        </div>
                      </div>
                    )}
                  </div>

                  {/* Password & Confirm Password Row */}
                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                    <div>
                      <div className="flex items-center justify-between mb-1">
                        <label
                          htmlFor="setup-pass"
                          className="text-xs font-semibold"
                          style={{ color: '#44403C' }}
                        >
                          Contraseña
                        </label>
                        <span
                          className="text-[10px] font-semibold"
                          style={{
                            color: passwordMetrics.hasMinLength ? '#065F46' : '#78716C'
                          }}
                        >
                          {passwordMetrics.hasMinLength
                            ? `✓ ${passwordMetrics.len} car.`
                            : `${passwordMetrics.len}/6 min`}
                        </span>
                      </div>

                      <div className="relative">
                        <Lock
                          className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 pointer-events-none"
                          style={{ color: '#78716C' }}
                        />
                        <input
                          id="setup-pass"
                          type={showSetupPass ? 'text' : 'password'}
                          value={setupPassword}
                          onChange={(e) => setSetupPassword(e.target.value)}
                          placeholder="••••••••"
                          className="w-full h-[40px] pl-9 pr-9 rounded-xl text-sm bg-white border outline-none transition-all placeholder:text-stone-400 focus:ring-3"
                          style={{
                            borderColor: '#E5DFD7',
                            color: '#1C1917',
                            '--tw-ring-color': 'rgba(30, 78, 121, 0.16)'
                          }}
                          onFocus={(e) => (e.target.style.borderColor = '#1E4E79')}
                          onBlur={(e) => (e.target.style.borderColor = '#E5DFD7')}
                        />
                        <button
                          type="button"
                          onClick={() => setShowSetupPass(!showSetupPass)}
                          className="absolute right-2.5 top-1/2 -translate-y-1/2 p-1 rounded-lg hover:bg-stone-100 transition-colors cursor-pointer"
                          style={{ color: '#78716C' }}
                          tabIndex={-1}
                        >
                          {showSetupPass ? (
                            <EyeOff className="w-3.5 h-3.5" />
                          ) : (
                            <Eye className="w-3.5 h-3.5" />
                          )}
                        </button>
                      </div>
                    </div>

                    <div>
                      <div className="flex items-center justify-between mb-1">
                        <label
                          htmlFor="setup-confirm"
                          className="text-xs font-semibold"
                          style={{ color: '#44403C' }}
                        >
                          Confirmar clave
                        </label>
                        {passwordMetrics.passwordsMatch && (
                          <span className="text-[10px] font-semibold" style={{ color: '#065F46' }}>
                            ✓ Coincide
                          </span>
                        )}
                        {passwordMetrics.passwordsMismatch && (
                          <span className="text-[10px] font-semibold" style={{ color: '#B91C1C' }}>
                            No coincide
                          </span>
                        )}
                      </div>

                      <div className="relative">
                        <ShieldCheck
                          className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 pointer-events-none"
                          style={{ color: '#78716C' }}
                        />
                        <input
                          id="setup-confirm"
                          type={showSetupConfirm ? 'text' : 'password'}
                          value={setupConfirm}
                          onChange={(e) => setSetupConfirm(e.target.value)}
                          placeholder="••••••••"
                          className="w-full h-[40px] pl-9 pr-9 rounded-xl text-sm bg-white border outline-none transition-all placeholder:text-stone-400 focus:ring-3"
                          style={{
                            borderColor: passwordMetrics.passwordsMismatch ? '#FCA5A5' : '#E5DFD7',
                            color: '#1C1917',
                            '--tw-ring-color': 'rgba(30, 78, 121, 0.16)'
                          }}
                          onFocus={(e) => (e.target.style.borderColor = '#1E4E79')}
                          onBlur={(e) =>
                            (e.target.style.borderColor = passwordMetrics.passwordsMismatch
                              ? '#FCA5A5'
                              : '#E5DFD7')
                          }
                        />
                        <button
                          type="button"
                          onClick={() => setShowSetupConfirm(!showSetupConfirm)}
                          className="absolute right-2.5 top-1/2 -translate-y-1/2 p-1 rounded-lg hover:bg-stone-100 transition-colors cursor-pointer"
                          style={{ color: '#78716C' }}
                          tabIndex={-1}
                        >
                          {showSetupConfirm ? (
                            <EyeOff className="w-3.5 h-3.5" />
                          ) : (
                            <Eye className="w-3.5 h-3.5" />
                          )}
                        </button>
                      </div>
                    </div>
                  </div>

                  {/* 4-Segment Modern Password Meter */}
                  <div className="grid grid-cols-4 gap-1.5">
                    {[1, 2, 3, 4].map((step) => (
                      <div
                        key={step}
                        className="h-1 rounded-full transition-all duration-300"
                        style={{
                          backgroundColor:
                            passwordMetrics.score >= step ? passwordMetrics.color : '#E5DFD7'
                        }}
                      />
                    ))}
                  </div>

                  {/* Primary Action Button */}
                  <div className="pt-1">
                    <button
                      type="submit"
                      className="w-full h-11 rounded-xl font-semibold text-sm text-white flex items-center justify-center gap-2 shadow-sm transition-all cursor-pointer active:scale-[0.99]"
                      style={{ backgroundColor: '#1E4E79' }}
                      onMouseEnter={(e) => (e.currentTarget.style.backgroundColor = '#163B5C')}
                      onMouseLeave={(e) => (e.currentTarget.style.backgroundColor = '#1E4E79')}
                    >
                      <span>Finalizar configuración y crear Admin</span>
                      <ArrowRight className="w-4 h-4" />
                    </button>
                  </div>
                </form>
              ) : (
                /* =========================================================== */
                /* FORM 2: STANDARD USER LOGIN (EMPLOYEES & ADMIN)             */
                /* =========================================================== */
                <form onSubmit={handleLoginSubmit} className="space-y-4" noValidate>
                  <div>
                    <label
                      htmlFor="login-user"
                      className="block text-xs font-semibold mb-1.5"
                      style={{ color: '#44403C' }}
                    >
                      Usuario
                    </label>
                    <div className="relative">
                      <User
                        className="w-4 h-4 absolute left-3.5 top-1/2 -translate-y-1/2 pointer-events-none"
                        style={{ color: '#78716C' }}
                      />
                      <input
                        id="login-user"
                        type="text"
                        value={loginUsername}
                        onChange={(e) => setLoginUsername(e.target.value)}
                        placeholder="Ingresa tu usuario"
                        className="w-full h-[42px] pl-10 pr-3 rounded-xl text-sm bg-white border outline-none transition-all placeholder:text-stone-400 focus:ring-3"
                        style={{
                          borderColor: '#E5DFD7',
                          color: '#1C1917',
                          '--tw-ring-color': 'rgba(30, 78, 121, 0.16)'
                        }}
                        onFocus={(e) => (e.target.style.borderColor = '#1E4E79')}
                        onBlur={(e) => (e.target.style.borderColor = '#E5DFD7')}
                      />
                    </div>
                  </div>

                  <div>
                    <label
                      htmlFor="login-pass"
                      className="block text-xs font-semibold mb-1.5"
                      style={{ color: '#44403C' }}
                    >
                      Contraseña
                    </label>

                    <div className="relative">
                      <Lock
                        className="w-4 h-4 absolute left-3.5 top-1/2 -translate-y-1/2 pointer-events-none"
                        style={{ color: '#78716C' }}
                      />
                      <input
                        id="login-pass"
                        type={showLoginPass ? 'text' : 'password'}
                        value={loginPassword}
                        onChange={(e) => setLoginPassword(e.target.value)}
                        placeholder="••••••••"
                        className="w-full h-[42px] pl-10 pr-10 rounded-xl text-sm bg-white border outline-none transition-all placeholder:text-stone-400 focus:ring-3"
                        style={{
                          borderColor: '#E5DFD7',
                          color: '#1C1917',
                          '--tw-ring-color': 'rgba(30, 78, 121, 0.16)'
                        }}
                        onFocus={(e) => (e.target.style.borderColor = '#1E4E79')}
                        onBlur={(e) => (e.target.style.borderColor = '#E5DFD7')}
                      />
                      <button
                        type="button"
                        onClick={() => setShowLoginPass(!showLoginPass)}
                        className="absolute right-3 top-1/2 -translate-y-1/2 p-1 rounded-lg hover:bg-stone-100 transition-colors cursor-pointer"
                        style={{ color: '#78716C' }}
                        tabIndex={-1}
                      >
                        {showLoginPass ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
                      </button>
                    </div>
                  </div>

                  {/* Remember Last User Checkbox */}
                  <div className="flex items-center justify-between pt-0.5">
                    <label
                      className="inline-flex items-center gap-2 cursor-pointer text-xs font-medium"
                      style={{ color: '#44403C' }}
                    >
                      <input
                        type="checkbox"
                        checked={rememberSession}
                        onChange={(e) => setRememberSession(e.target.checked)}
                        className="w-4 h-4 rounded accent-[#1E4E79] cursor-pointer"
                      />
                      Recordar último usuario en este equipo
                    </label>
                  </div>

                  {/* Administrator-Managed Access Info Banner */}
                  <div
                    className="p-3.5 rounded-xl border flex items-start gap-2.5 text-xs leading-relaxed"
                    style={{
                      backgroundColor: '#EFF5FA',
                      borderColor: '#BDD3E8',
                      color: '#163B5C'
                    }}
                  >
                    <Info className="w-4 h-4 shrink-0 mt-0.5" style={{ color: '#1E4E79' }} />
                    <span>
                      El acceso es gestionado por el administrador. Si aún no tienes cuenta o
                      necesitas restablecer tu clave, solicítalo directamente al administrador del
                      sistema.
                    </span>
                  </div>

                  <div className="pt-1">
                    <button
                      type="submit"
                      className="w-full h-11 rounded-xl font-semibold text-sm text-white flex items-center justify-center gap-2 shadow-sm transition-all cursor-pointer active:scale-[0.99]"
                      style={{ backgroundColor: '#1E4E79' }}
                      onMouseEnter={(e) => (e.currentTarget.style.backgroundColor = '#163B5C')}
                      onMouseLeave={(e) => (e.currentTarget.style.backgroundColor = '#1E4E79')}
                    >
                      <span>Iniciar sesión</span>
                      <ArrowRight className="w-4 h-4" />
                    </button>
                  </div>
                </form>
              )}

              {/* Clean Secondary Exit Action (Without local folder path) */}
              <div
                className="mt-5 pt-3.5 border-t flex items-center justify-end"
                style={{ borderColor: '#E5DFD7' }}
              >
                <button
                  type="button"
                  onClick={() =>
                    setFeedback({
                      type: 'error',
                      message: 'Saliendo de StockFlow...'
                    })
                  }
                  className="inline-flex items-center gap-1.5 text-xs font-semibold px-2.5 py-1.5 rounded-lg transition-colors hover:bg-stone-200/60 cursor-pointer"
                  style={{ color: '#78716C' }}
                >
                  <LogOut className="w-3.5 h-3.5" />
                  <span>Salir de la aplicación</span>
                </button>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}