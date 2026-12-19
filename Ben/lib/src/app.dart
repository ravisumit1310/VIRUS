import 'package:flutter/material.dart';

import 'features/agent/agent_screen.dart';
import 'features/phone/phone_screen.dart';
import 'features/settings/settings_screen.dart';

class BenApp extends StatefulWidget {
  const BenApp({super.key});

  @override
  State<BenApp> createState() => _BenAppState();
}

class _BenAppState extends State<BenApp> {
  int selectedTab = 0;
  int settingsVersion = 0;

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Ben',
      theme: ThemeData(
        colorScheme: ColorScheme.fromSeed(seedColor: const Color(0xFF4355B9)),
        useMaterial3: true,
      ),
      home: Scaffold(
        appBar: AppBar(title: const Text('Ben')),
        body: IndexedStack(
          index: selectedTab,
          children: [
            AgentScreen(
              settingsVersion: settingsVersion,
              onOpenSettings: () => setState(() => selectedTab = 2),
            ),
            const PhoneScreen(),
            SettingsScreen(onChanged: () => setState(() => settingsVersion++)),
          ],
        ),
        bottomNavigationBar: NavigationBar(
          selectedIndex: selectedTab,
          onDestinationSelected: (index) => setState(() => selectedTab = index),
          destinations: const [
            NavigationDestination(
              icon: Icon(Icons.chat_bubble_outline),
              label: 'Agent',
            ),
            NavigationDestination(
              icon: Icon(Icons.phone_outlined),
              label: 'Phone',
            ),
            NavigationDestination(
              icon: Icon(Icons.settings_outlined),
              label: 'Settings',
            ),
          ],
        ),
      ),
    );
  }
}
