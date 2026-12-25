import js from '@eslint/js';
import tseslint from '@typescript-eslint/eslint-plugin';
import tsparser from '@typescript-eslint/parser';
import reactPlugin from 'eslint-plugin-react';
import reactHooks from 'eslint-plugin-react-hooks';
import prettier from 'eslint-config-prettier';
import { frontendImportRules, NO_EXTENSION_PATTERN } from '../../eslint.frontend-imports.mjs';
import { settleRule } from '../../eslint.settle-rule.mjs';

export default [
  js.configs.recommended,
  ...frontendImportRules,
  {
    files: ['src/**/*.{ts,tsx}'],
    languageOptions: {
      parser: tsparser,
      parserOptions: {
        ecmaVersion: 'latest',
        sourceType: 'module',
        ecmaFeatures: { jsx: true },
      },
      globals: {
        window: 'readonly',
        document: 'readonly',
        Element: 'readonly',
        HTMLElement: 'readonly',
        HTMLButtonElement: 'readonly',
        HTMLInputElement: 'readonly',
        HTMLDivElement: 'readonly',
        HTMLFormElement: 'readonly',
        HTMLVideoElement: 'readonly',
        MediaStream: 'readonly',
        RTCPeerConnection: 'readonly',
        RTCPeerConnectionState: 'readonly',
        RTCSessionDescriptionInit: 'readonly',
        RTCStatsReport: 'readonly',
        performance: 'readonly',
        requestAnimationFrame: 'readonly',
        AbortController: 'readonly',
        AbortSignal: 'readonly',
        ResizeObserver: 'readonly',
        DOMException: 'readonly',
        Response: 'readonly',
        Request: 'readonly',
        RequestInfo: 'readonly',
        Node: 'readonly',
        RequestInit: 'readonly',
        WebSocket: 'readonly',
        fetch: 'readonly',
        URL: 'readonly',
        console: 'readonly',
        setTimeout: 'readonly',
        clearTimeout: 'readonly',
        globalThis: 'readonly',
        crypto: 'readonly',
      },
    },
    plugins: {
      '@typescript-eslint': tseslint,
      react: reactPlugin,
      'react-hooks': reactHooks,
    },
    settings: { react: { version: '19' } },
    rules: {
      ...tseslint.configs.recommended.rules,
      ...reactPlugin.configs.recommended.rules,
      ...reactHooks.configs.recommended.rules,
      'react/react-in-jsx-scope': 'off',
      'react/prop-types': 'off',
      '@typescript-eslint/no-unused-vars': ['error', { argsIgnorePattern: '^_' }],
      'no-useless-assignment': 'error',
    },
  },
  settleRule,
  // Module Federation shares only what app code imports, so a slice reached from inside
  // `shared` loads again in the remote, and the host store has no middleware for the copy.
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/api/**', 'src/**/*.test.{ts,tsx}'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            NO_EXTENSION_PATTERN,
            {
              regex: '^(@smart-sentinel-eye/shared/api(/.*)?|(\\.\\./)+api(/.*)?)$',
              caseSensitive: true,
              importNamePattern: '^use[A-Z]|Api$',
              allowTypeImports: true,
              message:
                'A federated remote would load a second instance of this API slice, which the host ' +
                'store does not know. Call the query hook in the app and pass its result in.',
            },
          ],
        },
      ],
    },
  },
  // ADR-0169 — a composite in apps/shared does not assume a Redux store. A
  // component under `src/ui/composites/**` must render without a Redux
  // `<Provider>` in the tree: it takes data and callbacks as props, and the
  // query or dispatch lives in the feature-level container that renders it.
  // `src/api/**` and `src/ui/primitives/**` are the ADR's explicit
  // exemptions and are not touched here. A composite's own test file is
  // exempt too — it is allowed to build a store around the component under
  // test (`ignores` below).
  //
  // The third `patterns` entry (#2801) widens detection past the literal
  // react-redux/@reduxjs/toolkit specifiers: a composite reaching a generated
  // RTK Query hook or an `Api`-suffixed slice object straight from
  // `shared/api` (package or relative specifier) needs a store exactly the
  // same way, and the rule's literal-name match couldn't see it. #2846 and
  // #2847 removed the only two real instances (CameraViewer, BackdropControls
  // + FrameGrabber) before this entry was added, so it starts at zero
  // violations — confirmed by this block's own "lints clean" guard test, not
  // assumed.
  //
  // LIMITS, stated not assumed away (spec 321 §5):
  //   * Static import/export specifiers only — `require('react-redux')` or a
  //     dynamically-constructed module string is invisible to this rule.
  //   * `allowTypeImports` stays at its default (`false`) for the
  //     react-redux/@reduxjs/toolkit entries: the ADR says "imports", and a
  //     type-only import still names the module. The `shared/api` entry sets
  //     `allowTypeImports: true` instead (#2801) — a type-only import of a
  //     response shape (`import type { StreamHealth }`) names no hook and
  //     reaches no store.
  {
    files: ['src/ui/composites/**/*.{ts,tsx}'],
    ignores: ['src/ui/composites/**/*.test.{ts,tsx}'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          paths: [
            {
              name: 'react-redux',
              message:
                'A composite under apps/shared/src/ui/composites does not assume a Redux store ' +
                '(ADR-0169). Take data and callbacks as props; put the query or dispatch in the ' +
                'feature-level container that renders this composite.',
            },
            {
              name: '@reduxjs/toolkit',
              message:
                'A composite under apps/shared/src/ui/composites does not assume a Redux store ' +
                '(ADR-0169). Take data and callbacks as props; put the query or dispatch in the ' +
                'feature-level container that renders this composite.',
            },
          ],
          patterns: [
            NO_EXTENSION_PATTERN,
            {
              group: ['react-redux/*', '@reduxjs/toolkit/*'],
              message:
                'A composite under apps/shared/src/ui/composites does not assume a Redux store ' +
                '(ADR-0169). Take data and callbacks as props; put the query or dispatch in the ' +
                'feature-level container that renders this composite.',
            },
            {
              regex: '^(@smart-sentinel-eye/shared/api(/.*)?|(\\.\\./)+api(/.*)?)$',
              caseSensitive: true,
              importNamePattern: '^use[A-Z]|Api$',
              allowTypeImports: true,
              message:
                'A composite under apps/shared/src/ui/composites does not assume a Redux store ' +
                '(ADR-0169). A hook or API-slice object from shared/api needs a store the same ' +
                'way react-redux does; take the result as props instead.',
            },
          ],
        },
      ],
    },
  },
  prettier,
];
