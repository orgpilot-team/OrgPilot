// Canonical theme selector icon geometry and labels, used by both WebApp and Keycloak.
export const themeSwitchOptions = [
  {
    value: 'dark',
    label: { fa: 'حالت تیره', en: 'Dark mode' },
    shapes: [
      { kind: 'path', d: 'M15.5 2.2C8.9 4 4.6 9.9 4.6 16.7c0 8.1 6.1 14.5 14.1 14.5 6.9 0 12.7-4.6 14.5-10.7-5.4 1.7-10.7.3-14.2-3.3-3.7-3.9-4.8-9.6-3.5-15Z', strokeWidth: 2.45, strokeLinejoin: 'round' },
    ],
  },
  {
    value: 'light',
    label: { fa: 'حالت روشن', en: 'Light mode' },
    shapes: [
      { kind: 'circle', cx: 18, cy: 18, r: 8.6, strokeWidth: 2.3 },
      { kind: 'path', d: 'M18 2.9v1.7m0 26.8v1.7M2.9 18h1.7m26.8 0h1.7M7.3 7.3l1.2 1.2m19 19 1.2 1.2M7.3 28.7l1.2-1.2m19-19 1.2-1.2', strokeWidth: 2.3, strokeLinecap: 'round' },
    ],
  },
] as const
