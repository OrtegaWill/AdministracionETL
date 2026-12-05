import { Routes } from '@angular/router';
import { Shell } from './core/layout/shell';

export const routes: Routes = [
  {
    path: '',
    component: Shell,
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      { path: 'dashboard', title: 'Dashboard', loadComponent: () => import('./features/dashboard/dashboard').then((m) => m.Dashboard) },
      { path: 'catalogos/conexiones', title: 'Conexiones', loadComponent: () => import('./features/catalogos/conexiones').then((m) => m.Conexiones) },
      { path: 'catalogos/conexiones/:id', title: 'Conexiones', loadComponent: () => import('./features/catalogos/conexiones').then((m) => m.Conexiones) },
      { path: 'catalogos/propiedades', title: 'Propiedades', loadComponent: () => import('./features/catalogos/listas-simples').then((m) => m.Propiedades) },
      { path: 'catalogos/procesos', title: 'Procesos', loadComponent: () => import('./features/catalogos/procesos').then((m) => m.Procesos) },
      { path: 'catalogos/procesos/:id', title: 'Procesos', loadComponent: () => import('./features/catalogos/procesos').then((m) => m.Procesos) },
      { path: 'catalogos/correos', title: 'Correos', loadComponent: () => import('./features/catalogos/listas-simples').then((m) => m.Correos) },
      { path: 'configuracion/configuraciones', title: 'Configuraciones', loadComponent: () => import('./features/configuracion/configuraciones').then((m) => m.Configuraciones) },
      { path: 'configuracion/configuraciones/:id', title: 'Configuración', loadComponent: () => import('./features/configuracion/configuraciones').then((m) => m.ConfiguracionDetalle) },
      { path: 'configuracion/procedimientos', title: 'Procedimientos', loadComponent: () => import('./features/catalogos/listas-simples').then((m) => m.Procedimientos) },
      { path: 'exploracion', title: 'Exploración ETL', loadComponent: () => import('./features/exploracion/exploracion').then((m) => m.Exploracion) },
      { path: 'replicacion', title: 'Replicación', loadComponent: () => import('./features/replicacion/replicacion').then((m) => m.Replicacion) },
      { path: 'diagnostico', title: 'Diagnóstico', loadComponent: () => import('./features/diagnostico/diagnostico').then((m) => m.Diagnostico) },
      { path: 'asistente', title: 'Asistente ETL', loadComponent: () => import('./features/asistente/asistente').then((m) => m.Asistente) },
      { path: 'flujos', title: 'Flujos', loadComponent: () => import('./features/flujos/flujos').then((m) => m.Flujos) },
      { path: 'comparador', title: 'Comparador', loadComponent: () => import('./features/comparador/comparador').then((m) => m.Comparador) },
      { path: 'monitoreo/ejecuciones/:id', title: 'Ejecución', loadComponent: () => import('./features/monitoreo/traza').then((m) => m.Traza) },
      { path: 'monitoreo', title: 'Monitoreo', loadComponent: () => import('./features/monitoreo/monitoreo').then((m) => m.Monitoreo) },
      { path: 'ajustes', title: 'Ajustes', loadComponent: () => import('./features/ajustes/ajustes').then((m) => m.Ajustes) },
      { path: '**', redirectTo: 'dashboard' },
    ],
  },
];
