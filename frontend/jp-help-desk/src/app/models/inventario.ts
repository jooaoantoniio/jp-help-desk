/** Inventário do computador (InventarioResponse da API — Remote Management, Fase 2). */
export interface Inventario {
  /** Quando o agente coletou (relógio do computador). */
  coletadoEm: string;
  /** Quando o servidor recebeu. */
  recebidoEm: string;
  hardware: Hardware;
  usuarios: SessaoUsuario[];
  discos: Disco[];
  volumes: Volume[];
  redes: Rede[];
  softwares: Software[];
}

export interface Hardware {
  fabricante: string | null;
  modelo: string | null;
  numeroSerie: string | null;
  processador: string | null;
  nucleosFisicos: number | null;
  processadoresLogicos: number | null;
  memoriaTotalBytes: number | null;
}

export interface SessaoUsuario {
  /** DOMINIO\usuario. */
  usuario: string;
  tipoSessao: 'Console' | 'Remota' | 'Desconhecida' | string;
  /** false = sessão desconectada (o usuário saiu sem fazer logoff). */
  ativa: boolean;
}

export interface Disco {
  modelo: string;
  tamanhoBytes: number;
  tipoMidia: string | null;
  barramento: string | null;
}

export interface Volume {
  letra: string;
  rotulo: string | null;
  sistemaArquivos: string | null;
  tamanhoBytes: number;
  livreBytes: number;
}

export interface Rede {
  nome: string;
  descricao: string;
  mac: string | null;
  ipv4: string[];
  ipv6: string[];
  gateways: string[];
  velocidadeMbps: number | null;
}

export interface Software {
  nome: string;
  versao: string | null;
  fabricante: string | null;
  /** Data (yyyy-MM-dd) ou null quando o instalador não informa. */
  instaladoEm: string | null;
  escopo: string;
  arquitetura: string | null;
}

/** A partir deste uso o volume aparece em alerta. */
export const USO_DISCO_ALERTA = 90;

const UNIDADES = ['B', 'KB', 'MB', 'GB', 'TB', 'PB'];

/**
 * Tamanho legível em base 1024, como o Explorador de Arquivos mostra: 17179869184 → "16 GB",
 * 125829120000 → "117,2 GB". Discos físicos são vendidos em base 1000 — por isso um SSD de 512 GB
 * aparece como ~477 GB, igual ao Windows.
 */
export function formatarBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) {
    return '–';
  }

  let valor = bytes;
  let unidade = 0;
  while (valor >= 1024 && unidade < UNIDADES.length - 1) {
    valor /= 1024;
    unidade++;
  }

  const casas = unidade === 0 || valor >= 100 || Number.isInteger(valor) ? 0 : 1;
  return `${valor.toLocaleString('pt-BR', { minimumFractionDigits: casas, maximumFractionDigits: casas })} ${UNIDADES[unidade]}`;
}

/** Percentual usado do volume (0 a 100, inteiro). Volume de tamanho zero conta como 0%. */
export function percentualUso(volume: Pick<Volume, 'tamanhoBytes' | 'livreBytes'>): number {
  if (volume.tamanhoBytes <= 0) {
    return 0;
  }
  const usado = Math.min(volume.tamanhoBytes, Math.max(0, volume.tamanhoBytes - volume.livreBytes));
  return Math.round((usado / volume.tamanhoBytes) * 100);
}

/** Filtro da lista de programas: nome ou fabricante, sem diferenciar maiúsculas nem acentos. */
export function filtrarSoftwares(softwares: Software[], termo: string): Software[] {
  const busca = normalizar(termo.trim());
  if (!busca) {
    return softwares;
  }
  return softwares.filter((s) => normalizar(s.nome).includes(busca) || normalizar(s.fabricante ?? '').includes(busca));
}

function normalizar(texto: string): string {
  return texto.normalize('NFD').replace(/\p{Diacritic}/gu, '').toLowerCase();
}
