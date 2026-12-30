import 'package:ben/src/app.dart';
import 'package:ben/src/features/agent/agent_controller.dart';
import 'package:ben/src/features/agent/agent_widgets.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_markdown_plus/flutter_markdown_plus.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  const channel = MethodChannel('dev.sumit.ben/mi');

  setUp(() {
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (call) async {
          if (call.method == 'loadSettings') {
            return {
              'baseUrl': '',
              'project': 'ben',
              'serverPin': '',
              'certificateFingerprint': '',
              'conversationId': '',
            };
          }
          return null;
        });
  });

  tearDown(() {
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, null);
  });

  testWidgets('requires device setup before contacting MI', (tester) async {
    tester.view.physicalSize = const Size(360, 800);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    await tester.pumpWidget(const BenApp());
    await tester.pumpAndSettle();

    expect(find.textContaining('approved phone certificate'), findsOneWidget);
    expect(
      tester
          .widget<IconButton>(
            find.widgetWithIcon(IconButton, Icons.arrow_upward),
          )
          .onPressed,
      isNull,
    );
    await tester.tap(find.widgetWithText(TextButton, 'Settings'));
    await tester.pumpAndSettle();
    expect(find.text('MI gateway'), findsOneWidget);
  });

  testWidgets('renders selectable Markdown and copy action on a narrow phone', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(360, 800);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    const reply = '**Sumit**\n\n```csharp\nConsole.WriteLine("Hi");\n```';
    await tester.pumpWidget(
      const MaterialApp(
        home: Scaffold(
          body: AgentMessageList(
            entries: [ChatEntry(true, 'Show C# code'), ChatEntry(false, reply)],
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();
    final markdown = tester.widget<MarkdownBody>(find.byType(MarkdownBody));
    expect(markdown.data, reply);
    expect(markdown.selectable, isTrue);
    expect(find.byTooltip('Copy response'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('lists named chats and resumes one', (tester) async {
    var savedId = '';
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (call) async {
          if (call.method == 'loadSettings') {
            return {
              'baseUrl': 'https://mi.example:5187',
              'project': 'ben',
              'serverPin': '',
              'certificateFingerprint': 'approved',
              'conversationId': savedId,
            };
          }
          if (call.method == 'saveConversationId') {
            savedId = call.arguments['id'] as String;
            return null;
          }
          if (call.method == 'request') {
            final kind = call.arguments['kind'];
            if (kind == 'chats') {
              return {
                'status': 200,
                'body':
                    '{"conversations":[{"id":"d1849c05-dedc-4371-b51a-95f72129e978","title":"Trip planning"}]}',
              };
            }
            if (kind == 'history') {
              return {
                'status': 200,
                'body':
                    '{"title":"Trip planning","messages":[{"role":"user","content":"Plan a trip"}]}',
              };
            }
          }
          return null;
        });
    await tester.pumpWidget(const BenApp());
    await tester.pumpAndSettle();
    await tester.tap(find.byTooltip('Conversation options'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Chats'));
    await tester.pumpAndSettle();
    expect(find.text('Trip planning'), findsOneWidget);
    await tester.tap(find.text('Trip planning'));
    await tester.pumpAndSettle();
    expect(find.text('Plan a trip'), findsOneWidget);
    expect(find.text('Trip planning'), findsOneWidget);
  });

  testWidgets('loads a saved conversation on launch', (tester) async {
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (call) async {
          if (call.method == 'loadSettings') {
            return {
              'baseUrl': 'https://mi.example:5187',
              'project': 'ben',
              'serverPin': '',
              'certificateFingerprint': 'approved',
              'conversationId': 'd1849c05-dedc-4371-b51a-95f72129e978',
            };
          }
          if (call.method == 'request') {
            expect(call.arguments['kind'], 'history');
            return {
              'status': 200,
              'body':
                  '{"messages":[{"role":"user","content":"Remember blue mango 47"},{"role":"assistant","content":"I remember blue mango 47"}]}',
            };
          }
          return null;
        });
    await tester.pumpWidget(const BenApp());
    await tester.pumpAndSettle();
    expect(find.text('Remember blue mango 47'), findsOneWidget);
    expect(find.text('I remember blue mango 47'), findsOneWidget);
  });
}
