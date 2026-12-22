using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using VietDub.Core.Models;

namespace VietDub.WPF
{
    public partial class SubtitleQualityReportWindow : Window
    {
        private readonly SubtitleQualityReport _report;
        public int? SelectedSubtitleIndex { get; private set; }

        public SubtitleQualityReportWindow(SubtitleQualityReport report)
        {
            InitializeComponent();
            _report = report;

            TxtSummary.Text = _report.Summary;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            var list = _report.Issues.AsEnumerable();

            if (RbErrors.IsChecked == true)
            {
                list = list.Where(i => i.Severity == QualityIssueSeverity.Error);
            }
            else if (RbWarnings.IsChecked == true)
            {
                list = list.Where(i => i.Severity == QualityIssueSeverity.Warning);
            }
            else if (RbInfo.IsChecked == true)
            {
                list = list.Where(i => i.Severity == QualityIssueSeverity.Info);
            }

            DgIssues.ItemsSource = list.ToList();
        }

        private void Filter_Checked(object sender, RoutedEventArgs e)
        {
            if (IsLoaded)
            {
                ApplyFilter();
            }
        }

        private void DgIssues_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DgIssues.SelectedItem is SubtitleQualityIssue issue)
            {
                SelectedSubtitleIndex = issue.SubtitleIndex;
                DialogResult = true;
                Close();
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
