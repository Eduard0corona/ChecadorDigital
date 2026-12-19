require 'json'

package = JSON.parse(File.read(File.join(__dir__, '..', 'package.json')))

# Pod of the Expo module `JornadaDeviceKeys` (BLK-F0-002). It follows the template of the Expo modules of the installed SDK
# (see ExpoKeepAwake.podspec in the expo-keep-awake package). expo-modules-autolinking finds this file by its location
# and takes the pod name from the file name, and the Swift class to register from `expo-module.config.json`.
Pod::Spec.new do |s|
  s.name           = 'JornadaDeviceKeys'
  s.version        = package['version']
  s.summary        = package['description']
  s.description    = package['description']
  s.license        = package['license']
  # SUPUESTO: package.json has no "author" or "homepage" yet; these placeholders only satisfy the podspec schema. The
  # pod is always consumed from this repository through autolinking (:path), never from a spec repository.
  s.author         = package['author'] || 'Checador Digital'
  s.homepage       = package['homepage'] || 'https://homepage.invalid'
  # iOS 16.4 is the minimum of ExpoModulesCore in Expo SDK 58 (ExpoModulesCore.podspec). The module itself needs iOS 14
  # (App Attest) at least; Apple has no Secure Enclave or App Attest on the other Apple platforms this spec could target.
  s.platforms      = { :ios => '16.4' }
  # Language mode 5, like the modules of the SDK that do not use Swift 6 strict concurrency (ExpoKeepAwake uses '5.9').
  s.swift_version  = '5.9'
  s.source         = { git: 'https://github.com/expo/expo.git' }
  s.static_framework = true

  s.dependency 'ExpoModulesCore'

  # Linked explicitly although Swift autolinks imported frameworks: this is the list of Apple frameworks of the module.
  s.frameworks = 'CryptoKit', 'DeviceCheck', 'Security'

  # Only the Swift sources next to this file (the glob is not recursive). Tests/ holds the SwiftPM package that runs the
  # platform-independent tests (see docs/ios-notes.md) and must not be compiled into the app.
  s.source_files = '*.{h,m,swift}'

  s.pod_target_xcconfig = {
    'DEFINES_MODULE' => 'YES',
    'SWIFT_COMPILATION_MODE' => 'wholemodule'
  }
end
