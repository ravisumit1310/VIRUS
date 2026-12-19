class AppConfig {
  static const miBaseUrl = String.fromEnvironment('BEN_MI_BASE_URL');
  static const project = String.fromEnvironment(
    'BEN_MI_PROJECT',
    defaultValue: 'ben',
  );

  static Uri? get miUri {
    final uri = Uri.tryParse(miBaseUrl);
    if (uri == null ||
        uri.scheme != 'https' ||
        uri.host.isEmpty ||
        uri.userInfo.isNotEmpty ||
        uri.hasQuery ||
        uri.hasFragment) {
      return null;
    }
    return uri;
  }
}
