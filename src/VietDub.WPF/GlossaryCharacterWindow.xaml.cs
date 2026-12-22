using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using VietDub.Core.Models;

namespace VietDub.WPF
{
    public partial class GlossaryCharacterWindow : Window
    {
        private readonly GlossaryPackage _package;
        private readonly ObservableCollection<CharacterProfile> _characters = new();
        private readonly ObservableCollection<GlossaryEntry> _terms = new();

        public GlossaryPackage ResultPackage => _package;

        public GlossaryCharacterWindow(GlossaryPackage? existingPackage = null)
        {
            InitializeComponent();
            _package = existingPackage ?? new GlossaryPackage();

            ColGender.ItemsSource = Enum.GetValues(typeof(CharacterGender));

            foreach (var c in _package.Characters) _characters.Add(c);
            foreach (var t in _package.Terms) _terms.Add(t);

            DgCharacters.ItemsSource = _characters;
            DgTerms.ItemsSource = _terms;
        }

        private void BtnAddCharacter_Click(object sender, RoutedEventArgs e)
        {
            _characters.Add(new CharacterProfile
            {
                Name = "Nhân vật mới",
                Gender = CharacterGender.Male,
                PronounSelf = "tôi",
                CallingOthers = "bạn"
            });
        }

        private void BtnDeleteCharacter_Click(object sender, RoutedEventArgs e)
        {
            if (DgCharacters.SelectedItem is CharacterProfile selected)
            {
                _characters.Remove(selected);
            }
        }

        private void BtnAddTerm_Click(object sender, RoutedEventArgs e)
        {
            _terms.Add(new GlossaryEntry
            {
                SourceTerm = "Original term",
                TargetTerm = "Thuật ngữ tiếng Việt",
                Category = "Chung"
            });
        }

        private void BtnDeleteTerm_Click(object sender, RoutedEventArgs e)
        {
            if (DgTerms.SelectedItem is GlossaryEntry selected)
            {
                _terms.Remove(selected);
            }
        }

        private void BtnImportJson_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Chọn tệp từ điển JSON",
                Filter = "Tệp JSON (*.json)|*.json|Tất cả tệp (*.*)|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    string json = File.ReadAllText(dialog.FileName);
                    var imported = JsonSerializer.Deserialize<GlossaryPackage>(json);
                    if (imported != null)
                    {
                        _characters.Clear();
                        foreach (var c in imported.Characters) _characters.Add(c);
                        _terms.Clear();
                        foreach (var t in imported.Terms) _terms.Add(t);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Lỗi nạp tệp: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnExportJson_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Lưu tệp từ điển JSON",
                Filter = "Tệp JSON (*.json)|*.json",
                FileName = "glossary_characters.json"
            };

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    SyncToPackage();
                    string json = JsonSerializer.Serialize(_package, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(dialog.FileName, json);
                    MessageBox.Show("Đã xuất tệp JSON thành công!", "Xuất Từ Điển", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Lỗi lưu tệp: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void SyncToPackage()
        {
            _package.Characters.Clear();
            foreach (var c in _characters) _package.Characters.Add(c);

            _package.Terms.Clear();
            foreach (var t in _terms) _package.Terms.Add(t);
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            SyncToPackage();
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
