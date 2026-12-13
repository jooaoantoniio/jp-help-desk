/** Monitoramento contínuo (Fase 5c): GET /api/dispositivos/{id}/metricas. */

export type PeriodoMetricas = '1h' | '24h' | '7d' | '30d';

export interface PontoMetrica {
  /** Início do intervalo do ponto. */
  em: string;
  amostras: number;
  cpuMedia: number;
  cpuMaxima: number;
  memoriaMedia: number;
  memoriaMaxima: number;
  discoMaximo: number | null;
}

export interface AmostraMetrica {
  coletadaEm: string;
  cpuPercentual: number;
  memoriaPercentual: number;
  discoPercentual: number | null;
  discoUnidade: string | null;
}

export interface Metricas {
  periodo: PeriodoMetricas;
  inicio: string;
  fim: string;
  minutosPorPonto: number;
  ultima: AmostraMetrica | null;
  pontos: PontoMetrica[];
}

export const PERIODOS: readonly { valor: PeriodoMetricas; rotulo: string; descricao: string }[] = [
  { valor: '1h', rotulo: '1 hora', descricao: 'na última hora' },
  { valor: '24h', rotulo: '24 horas', descricao: 'nas últimas 24 horas' },
  { valor: '7d', rotulo: '7 dias', descricao: 'nos últimos 7 dias' },
  { valor: '30d', rotulo: '30 dias', descricao: 'nos últimos 30 dias' },
];

export interface SerieMetrica {
  chave: 'cpu' | 'memoria' | 'disco';
  rotulo: string;
  /** Tons 1 a 3 da paleta categórica validada (contraste baixo no claro: há rótulos e tabela). */
  cor: string;
  valor: (p: PontoMetrica) => number | null;
}

/** Ordem fixa: a cor segue a série, nunca a posição. */
export const SERIES: readonly SerieMetrica[] = [
  { chave: 'cpu', rotulo: 'CPU', cor: '#257de0', valor: (p) => p.cpuMedia },
  { chave: 'memoria', rotulo: 'Memória', cor: '#f47230', valor: (p) => p.memoriaMedia },
  { chave: 'disco', rotulo: 'Disco', cor: '#00b894', valor: (p) => p.discoMaximo },
];

/** Uma medição com mais que isso já não é "agora" (o agente manda uma por minuto). */
export const IDADE_AMOSTRA_RECENTE_MS = 3 * 60_000;

/** Área de desenho dentro do SVG (unidades do viewBox). */
export interface AreaGrafico {
  x: number;
  y: number;
  largura: number;
  altura: number;
}

export interface Coordenada {
  x: number;
  y: number;
}

/** "35,6%" sem depender do locale do navegador; "—" quando não há valor. */
export function formatarPercentual(valor: number | null | undefined): string {
  if (valor === null || valor === undefined) {
    return '—';
  }
  return `${valor.toFixed(1).replace('.', ',').replace(/,0$/, '')}%`;
}

/** Centro do intervalo do ponto, em ms. */
export function instantePonto(ponto: PontoMetrica, minutosPorPonto: number): number {
  return Date.parse(ponto.em) + (minutosPorPonto * 60_000) / 2;
}

export function posicaoX(ms: number, inicioMs: number, fimMs: number, area: AreaGrafico): number {
  const fracao = fimMs > inicioMs ? (ms - inicioMs) / (fimMs - inicioMs) : 0;
  return area.x + Math.min(Math.max(fracao, 0), 1) * area.largura;
}

export function posicaoY(percentual: number, area: AreaGrafico): number {
  return area.y + (1 - Math.min(Math.max(percentual, 0), 100) / 100) * area.altura;
}

/**
 * Trechos da linha de uma série. A linha é cortada onde falta ponto (computador desligado ou offline por mais de
 * um intervalo) ou valor (disco não informado): ligar as pontas inventaria medições que não existem.
 */
export function trechos(
  pontos: readonly PontoMetrica[],
  valor: (p: PontoMetrica) => number | null,
  inicioMs: number,
  fimMs: number,
  minutosPorPonto: number,
  area: AreaGrafico,
): Coordenada[][] {
  const resultado: Coordenada[][] = [];
  const intervaloMs = minutosPorPonto * 60_000;
  let atual: Coordenada[] = [];
  let anteriorMs: number | null = null;

  for (const ponto of pontos) {
    const v = valor(ponto);
    const ms = instantePonto(ponto, minutosPorPonto);
    const buraco = anteriorMs !== null && ms - anteriorMs > intervaloMs * 1.5;
    if (v === null || buraco) {
      if (atual.length > 0) {
        resultado.push(atual);
      }
      atual = [];
    }
    if (v !== null) {
      atual.push({ x: posicaoX(ms, inicioMs, fimMs, area), y: posicaoY(v, area) });
    }
    anteriorMs = ms;
  }

  if (atual.length > 0) {
    resultado.push(atual);
  }
  return resultado;
}

export function caminhoSvg(trecho: readonly Coordenada[]): string {
  return trecho.map((c, i) => `${i === 0 ? 'M' : 'L'}${c.x.toFixed(1)} ${c.y.toFixed(1)}`).join(' ');
}

function doisDigitos(n: number): string {
  return n.toString().padStart(2, '0');
}

/** Hora ou data local, sem depender do locale. */
export function rotuloTempo(ms: number, periodo: PeriodoMetricas): string {
  const d = new Date(ms);
  return periodo === '1h' || periodo === '24h'
    ? `${doisDigitos(d.getHours())}:${doisDigitos(d.getMinutes())}`
    : `${doisDigitos(d.getDate())}/${doisDigitos(d.getMonth() + 1)}`;
}

/** Data e hora local para a dica e a tabela ("13/12 14:05"). */
export function rotuloDataHora(ms: number): string {
  const d = new Date(ms);
  return `${doisDigitos(d.getDate())}/${doisDigitos(d.getMonth() + 1)} ${doisDigitos(d.getHours())}:${doisDigitos(d.getMinutes())}`;
}

const PASSO_MARCAS_MS: Record<PeriodoMetricas, number> = {
  '1h': 15 * 60_000,
  '24h': 6 * 3_600_000,
  '7d': 24 * 3_600_000,
  '30d': 7 * 24 * 3_600_000,
};

/** Marcas do eixo do tempo em horários "redondos" no fuso local (14:00, 14:15… ou meia-noite). */
export function marcasTempo(inicioMs: number, fimMs: number, periodo: PeriodoMetricas): { ms: number; rotulo: string }[] {
  const passo = PASSO_MARCAS_MS[periodo];
  const fuso = -new Date(inicioMs).getTimezoneOffset() * 60_000;
  const marcas: { ms: number; rotulo: string }[] = [];
  for (let ms = Math.ceil((inicioMs + fuso) / passo) * passo - fuso; ms <= fimMs; ms += passo) {
    marcas.push({ ms, rotulo: rotuloTempo(ms, periodo) });
  }
  return marcas;
}

/** Ponto cujo centro está mais perto do instante (para a linha vertical e a dica). */
export function pontoMaisProximo(
  pontos: readonly PontoMetrica[],
  ms: number,
  minutosPorPonto: number,
): PontoMetrica | null {
  let melhor: PontoMetrica | null = null;
  let menor = Number.POSITIVE_INFINITY;
  for (const ponto of pontos) {
    const distancia = Math.abs(instantePonto(ponto, minutosPorPonto) - ms);
    if (distancia < menor) {
      menor = distancia;
      melhor = ponto;
    }
  }
  return melhor;
}

/** "há 2 min", "há 3 h", "há 5 dias" ("agora" no primeiro minuto). */
export function idadeMedicao(coletadaEm: string, agoraMs: number): string {
  const minutos = Math.max(0, Math.floor((agoraMs - Date.parse(coletadaEm)) / 60_000));
  if (minutos < 1) {
    return 'agora';
  }
  if (minutos < 60) {
    return `há ${minutos} min`;
  }
  const horas = Math.floor(minutos / 60);
  if (horas < 24) {
    return `há ${horas} h`;
  }
  const dias = Math.floor(horas / 24);
  return `há ${dias} ${dias === 1 ? 'dia' : 'dias'}`;
}
