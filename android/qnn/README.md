# Qualcomm QNN runtime libraries

The parts of the Qualcomm AI Runtime SDK 2.52.0.261104 that the Android app packs in so that its AI model can run on a
Snapdragon's NPU (see `android/Halcyon.App/Qualcomm.targets`): the HTP backend, the on-device model preparer, and for
each NPU generation from v68 to v85 the phone's half (stub) and the NPU's half (skel).

They are Qualcomm's, not Phoenix's, and are under Qualcomm's AI Stack License (`LICENSE.pdf`; notices in
`QNN_NOTICE.txt`), which allows distributing them in object code as part of an application. They are here to build
Phoenix with, and are not covered by Phoenix's own licence.

To build with another version of the SDK, set `QairtSdk` (a property or an environment variable) to its version folder.
