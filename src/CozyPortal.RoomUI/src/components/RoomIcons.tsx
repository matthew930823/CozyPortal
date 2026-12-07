import React from 'react';

interface IconProps {
  size?: number;
  className?: string;
}

const baseProps = (size: number) => ({
  width: size,
  height: size,
  viewBox: '0 0 24 24',
  fill: 'none',
  stroke: 'currentColor',
  strokeWidth: 1.85,
  strokeLinecap: 'round' as const,
  strokeLinejoin: 'round' as const,
});

export const IconSun: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <circle cx="12" cy="12" r="4" />
    <path d="M12 2v2.2M12 19.8V22M4.93 4.93l1.56 1.56M17.51 17.51l1.56 1.56M2 12h2.2M19.8 12H22M4.93 19.07l1.56-1.56M17.51 6.49l1.56-1.56" />
  </svg>
);

export const IconSunset: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M12 10V3M4.9 12.9l1.4 1.4M19.1 12.9l-1.4 1.4M2 18h20M6 18a6 6 0 0 1 12 0" />
  </svg>
);

export const IconMoon: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M20.2 14.5A8.2 8.2 0 0 1 9.5 3.8a8.5 8.5 0 1 0 10.7 10.7Z" />
  </svg>
);

export const IconRain: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M6.5 14.5a3.5 3.5 0 0 1-.5-7 5.5 5.5 0 0 1 10.6 1.5A3.2 3.2 0 0 1 19 14.5Z" />
    <path d="M8.5 17.5 7.5 20.5M12.5 17.5 11.5 20.5M16.5 17.5 15.5 20.5" />
  </svg>
);

export const IconUndo: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M9 7 4 11l5 4" />
    <path d="M5 11h9.5a4.5 4.5 0 0 1 0 9H12" />
  </svg>
);

export const IconPortal: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <circle cx="12" cy="12" r="8.5" />
    <circle cx="12" cy="12" r="3" />
    <path d="M12 3.5v5.5M12 15v5.5M3.5 12H9M15 12h5.5" />
  </svg>
);

export const IconFolder: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M3 6.5A2 2 0 0 1 5 4.5h4.2l2 2.2H19a2 2 0 0 1 2 2v8.8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z" />
  </svg>
);

export const IconTrash: React.FC<IconProps> = ({ size = 14, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M4 6.5h16M9.5 6.5V4.2A1.2 1.2 0 0 1 10.7 3h2.6a1.2 1.2 0 0 1 1.2 1.2v2.3M6.5 6.5l1 13a1.5 1.5 0 0 0 1.5 1.5h6a1.5 1.5 0 0 0 1.5-1.5l1-13" />
  </svg>
);

export const IconClose: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M6 6l12 12M18 6 6 18" />
  </svg>
);

export const IconFile: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M6 3.5h8l5 5v11a1.5 1.5 0 0 1-1.5 1.5h-11A1.5 1.5 0 0 1 5 19.5V5A1.5 1.5 0 0 1 6.5 3.5Z" />
    <path d="M14 3.5v5h5" />
  </svg>
);

export const IconTaskbar: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <rect x="3" y="4" width="18" height="16" rx="2" />
    <path d="M3 15.5h18" />
  </svg>
);

export const IconSettings: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <circle cx="12" cy="12" r="3" />
    <path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 0 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 0 1-4 0v-.2a1.7 1.7 0 0 0-1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 0 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 0 1 0-4h.2a1.7 1.7 0 0 0 1.5-1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 0 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3h.1a1.7 1.7 0 0 0 1-1.5V3a2 2 0 0 1 4 0v.2a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 0 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8v.1a1.7 1.7 0 0 0 1.5 1H21a2 2 0 0 1 0 4h-.2a1.7 1.7 0 0 0-1.4 1Z" />
  </svg>
);

export const IconPlus: React.FC<IconProps> = ({ size = 16, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M12 5v14M5 12h14" />
  </svg>
);

export const IconPower: React.FC<IconProps> = ({ size = 15, className }) => (
  <svg {...baseProps(size)} className={className}>
    <path d="M12 2.8v8.4" />
    <path d="M6.4 5.8a7.8 7.8 0 1 0 11.2 0" />
  </svg>
);
