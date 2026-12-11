import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/moments/data/moment_media_store.dart';
import 'package:moment_path/features/moments/domain/moment.dart';

/// Tests for where a captured file lives on this device.
///
/// Against a real directory, because every property worth asserting is about the filesystem: a
/// file that left the camera's directory, a name the app chose rather than the plugin's, and a
/// deletion that does not throw when the tidying was already done.
void main() {
  late Directory root;
  late Directory camera;
  late MomentMediaStore store;

  setUp(() {
    root = Directory.systemTemp.createTempSync('moment_media_store');
    camera = Directory.systemTemp.createTempSync('moment_camera');

    // Deliberately a directory that does not exist yet: the store is built before the app has
    // touched the disk, and the first capture has to create it.
    store = MomentMediaStore(
      Directory('${root.path}${Platform.pathSeparator}media'),
    );
  });

  tearDown(() {
    for (final directory in [root, camera]) {
      try {
        if (directory.existsSync()) {
          directory.deleteSync(recursive: true);
        }
      } on FileSystemException {
        // Windows holds a handle briefly after a close; the operating system owns the temporary
        // directory, and failing a passing test over it would be noise.
      }
    }
  });

  String cameraFile({String name = 'IMG_0001.jpg', int bytes = 128}) {
    final file = File('${camera.path}${Platform.pathSeparator}$name');

    file.writeAsBytesSync(List<int>.filled(bytes, 3));

    return file.path;
  }

  test('adopting a camera file moves it and names it after the Moment', () async {
    final source = cameraFile();

    final path = await store.adopt(
      sourcePath: source,
      clientMomentId: 'm1',
      kind: MomentMediaKind.photo,
    );

    // The app's own name, not the plugin's. A file named by the camera would be a name the app
    // has to remember somewhere else.
    expect(path, endsWith('m1.jpg'));
    expect(File(path).existsSync(), isTrue);
    expect(File(source).existsSync(), isFalse);
  });

  test('a video gets the extension the server will give it', () async {
    final path = await store.adopt(
      sourcePath: cameraFile(name: 'VID_0001.tmp'),
      clientMomentId: 'm1',
      kind: MomentMediaKind.video,
    );

    expect(path, endsWith('m1.mp4'));
  });

  test('the directory is created on first use', () async {
    final path = await store.adopt(
      sourcePath: cameraFile(),
      clientMomentId: 'm1',
      kind: MomentMediaKind.photo,
    );

    expect(Directory(File(path).parent.path).existsSync(), isTrue);
  });

  test('writing bytes stores exactly those bytes', () async {
    final path = await store.write(
      bytes: List<int>.filled(512, 9),
      clientMomentId: 'm1',
      kind: MomentMediaKind.photo,
    );

    expect(await store.sizeOf(path), 512);
    expect(File(path).readAsBytesSync().first, 9);
  });

  test('two Moments get two files', () async {
    final first = await store.adopt(
      sourcePath: cameraFile(name: 'a.jpg'),
      clientMomentId: 'm1',
      kind: MomentMediaKind.photo,
    );

    final second = await store.adopt(
      sourcePath: cameraFile(name: 'b.jpg'),
      clientMomentId: 'm2',
      kind: MomentMediaKind.photo,
    );

    expect(first, isNot(second));
    expect(File(first).existsSync(), isTrue);
    expect(File(second).existsSync(), isTrue);
  });

  test('re-adopting the same Moment replaces its file rather than leaving two', () async {
    await store.adopt(
      sourcePath: cameraFile(name: 'first.jpg', bytes: 100),
      clientMomentId: 'm1',
      kind: MomentMediaKind.photo,
    );

    final second = await store.adopt(
      sourcePath: cameraFile(name: 'second.jpg', bytes: 200),
      clientMomentId: 'm1',
      kind: MomentMediaKind.photo,
    );

    // A retaken photo overwrites its own file. The alternative is a directory that grows every
    // time somebody is not happy with a picture.
    expect(await store.sizeOf(second), 200);
    expect(Directory(File(second).parent.path).listSync().length, 1);
  });

  test('removing a file removes it', () async {
    final path = await store.write(
      bytes: const [1, 2, 3],
      clientMomentId: 'm1',
      kind: MomentMediaKind.photo,
    );

    await store.remove(path);

    expect(File(path).existsSync(), isFalse);
  });

  test('removing what is already gone is not an error', () async {
    // Every caller is a cleanup path, and a cleanup that throws because the tidying was already
    // done is worse than no cleanup at all.
    await expectLater(
      store.remove('${root.path}${Platform.pathSeparator}never-existed.jpg'),
      completes,
    );

    await expectLater(
      store.remove(
        '${root.path}${Platform.pathSeparator}no-such-directory'
        '${Platform.pathSeparator}file.jpg',
      ),
      completes,
    );
  });

  test('the size of a file that is not there is zero rather than a crash', () async {
    expect(await store.sizeOf('${root.path}/nothing.jpg'), 0);
    expect(await store.exists('${root.path}/nothing.jpg'), isFalse);
  });

  test('adopting a file that is not there fails loudly', () async {
    // The one case that must not be swallowed: a capture whose file vanished has to be refused,
    // not stored as a Moment pointing at nothing.
    await expectLater(
      store.adopt(
        sourcePath: '${camera.path}${Platform.pathSeparator}never-written.jpg',
        clientMomentId: 'm1',
        kind: MomentMediaKind.photo,
      ),
      throwsA(isA<FileSystemException>()),
    );
  });
}
