/** Moldura do item sem foto (ADR-0064): convite só para quem pode cadastrar. */
import { fireEvent, render, screen } from '@testing-library/react-native';

import { ItemPhotoFrame, ItemThumb } from '@/components/ui';

jest.mock('expo-image', () => {
  const { View } = jest.requireActual('react-native');
  return { Image: () => <View testID="photo" /> };
});

const hidden = { includeHiddenElements: true };

test('miniatura: moldura sem foto, foto quando existe', async () => {
  const view = await render(<ItemThumb imageUrl={null} kind="dish" invite />);
  expect(screen.getByTestId('item-thumb-empty', hidden)).toBeTruthy();
  await view.rerender(<ItemThumb imageUrl="https://img.test/a.jpg" kind="dish" invite />);
  expect(screen.queryByTestId('item-thumb-empty', hidden)).toBeNull();
  expect(screen.getByTestId('photo')).toBeTruthy();
});

test('moldura grande: quem cadastra toca nela para escolher a foto', async () => {
  const onAdd = jest.fn();
  await render(<ItemPhotoFrame imageUrl={null} kind="combo" onAdd={onAdd} />);
  await fireEvent.press(screen.getByLabelText('Adicionar foto'));
  expect(onAdd).toHaveBeenCalledTimes(1);
});

test('moldura grande: quem só consulta vê "Sem foto", sem botão', async () => {
  await render(<ItemPhotoFrame imageUrl={null} kind="dish" />);
  expect(screen.getByText('Sem foto')).toBeTruthy();
  expect(screen.queryByLabelText('Adicionar foto')).toBeNull();
});
