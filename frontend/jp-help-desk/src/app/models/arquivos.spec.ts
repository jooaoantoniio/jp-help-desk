import { filtrarItens, formatarTamanho, ItemPasta, juntarCaminho, partesCaminho } from './arquivos';

describe('arquivos (modelo)', () => {
  it('monta a trilha de pastas a partir do caminho', () => {
    expect(partesCaminho('')).toEqual([{ rotulo: 'Este computador', caminho: '' }]);
    expect(partesCaminho('C:\\')).toEqual([
      { rotulo: 'Este computador', caminho: '' },
      { rotulo: 'C:\\', caminho: 'C:\\' },
    ]);
    expect(partesCaminho('C:/Users//ana\\')).toEqual([
      { rotulo: 'Este computador', caminho: '' },
      { rotulo: 'C:\\', caminho: 'C:\\' },
      { rotulo: 'Users', caminho: 'C:\\Users' },
      { rotulo: 'ana', caminho: 'C:\\Users\\ana' },
    ]);
  });

  it('junta pasta e nome com uma barra só', () => {
    expect(juntarCaminho('C:\\', 'Users')).toBe('C:\\Users');
    expect(juntarCaminho('C:\\Users', 'ana')).toBe('C:\\Users\\ana');
  });

  it('formata tamanhos com vírgula', () => {
    expect(formatarTamanho(0)).toBe('0 B');
    expect(formatarTamanho(1023)).toBe('1023 B');
    expect(formatarTamanho(1536)).toBe('1,5 KB');
    expect(formatarTamanho(20 * 1024 * 1024)).toBe('20,0 MB');
    expect(formatarTamanho(3 * 1024 ** 3)).toBe('3,0 GB');
  });

  it('filtra sem acento e sem diferenciar maiúsculas', () => {
    const itens: ItemPasta[] = [
      { nome: 'Relatório.xlsx', pasta: false, tamanhoBytes: 1, modificadoEm: null },
      { nome: 'fotos', pasta: true, tamanhoBytes: null, modificadoEm: null },
    ];

    expect(filtrarItens(itens, 'RELATORIO').map((i) => i.nome)).toEqual(['Relatório.xlsx']);
    expect(filtrarItens(itens, '  ')).toHaveLength(2);
  });
});
