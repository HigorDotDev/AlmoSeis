/** 08 §8.7 `(auth)/invitation/[code]`: as mesmas conferências de campo do cadastro. E-mail opcional, sem código. */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react-native';

import { ApiError } from '@/api/errors';
import InvitationScreen from '@/features/auth/screens/InvitationScreen';
import { MOBILE_ERROR } from '@/lib/phone';

jest.mock('expo-router', () => ({
  router: { push: jest.fn(), back: jest.fn(), replace: jest.fn() },
  Stack: { Screen: () => null },
  useLocalSearchParams: () => ({ code: 'ABCD2345' }),
}));

const mockAccept = jest.fn();
jest.mock('@/api/endpoints/tenant', () => ({
  ...jest.requireActual('@/api/endpoints/tenant'),
  invitationsApi: {
    preview: async () => ({ data: { tenantName: 'Lanches do Beto', roles: ['ATTENDANT'], invitedBy: 'Beto' } }),
    accept: (...args: unknown[]) => mockAccept(...args),
  },
}));

const type = async (label: string, text: string) => {
  await fireEvent.changeText(screen.getByLabelText(label), text);
  await fireEvent(screen.getByLabelText(label), 'blur');
};

describe('conta pelo convite', () => {
  it('confere cada campo ao sair dele e mostra no campo o que o servidor recusou', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 }, mutations: { retry: false, gcTime: 0 } } });
    await render(
      <QueryClientProvider client={client}>
        <InvitationScreen />
      </QueryClientProvider>,
    );
    await screen.findByLabelText('Nome completo');

    await type('Celular com DDD', '00000000000');
    expect(await screen.findByText(MOBILE_ERROR)).toBeTruthy();
    await type('E-mail (opcional)', 'beto@');
    expect(await screen.findByText('E-mail inválido.')).toBeTruthy();
    await type('Senha', '123');
    expect(await screen.findByText('Pelo menos 8 caracteres.')).toBeTruthy();
    expect(mockAccept).not.toHaveBeenCalled();

    mockAccept.mockRejectedValue(
      new ApiError(409, { errorCode: 'PhoneAlreadyRegistered', errors: { 'newAccount.phoneNumber': ['Este telefone já está cadastrado.'] } }),
    );
    await type('Nome completo', 'Beto Lima');
    await type('Celular com DDD', '34999990002');
    await type('E-mail (opcional)', '');
    await type('Senha', 'S3nha-forte!');
    await type('Nome que aparece no app', 'Beto');
    await fireEvent.press(screen.getByLabelText('Aceitar convite'));
    await waitFor(() => expect(mockAccept).toHaveBeenCalledTimes(1));
    expect(mockAccept.mock.calls[0]![1]).toMatchObject({ newAccount: { email: null, phoneNumber: '+5534999990002' } });
    // Uma vez no aviso e outra no campo.
    await waitFor(() => expect(screen.getAllByText('Este telefone já está cadastrado.')).toHaveLength(2));
    client.clear();
  });
});
