# 마우스 번역기 (HoverTranslate)

마우스를 올린 글자를 알아보고 번역해 주는 Windows 프로그램입니다. 글자 인식과 번역이 모두 내 PC 안에서 처리되어, 화면 글자를 밖으로 보내지 않습니다. 인터넷은 번역 모델을 받을 때, 언어를 설치할 때, 새 버전을 확인할 때만 씁니다.

## 설치

1. [Releases](../../releases/latest)에서 `HoverTranslate-Setup.exe`를 내려받아 실행합니다. 관리자 권한은 필요 없습니다.
2. 앱을 처음 켜면 번역 모델을 저장할 곳을 묻고 내려받습니다.

아직 서명하지 않은 프로그램이라 Windows가 "PC를 보호했습니다"라고 알릴 수 있습니다. 이 저장소에서 받은 파일이 맞다면 **추가 정보 → 실행**을 누르세요.

필요한 것: Windows 10 버전 2004 이상(64비트), 저장 공간 약 1.5GB부터, [Microsoft Visual C++ 재배포 패키지(x64)](https://aka.ms/vs/17/release/vc_redist.x64.exe)

## 기능

- **마우스를 올려 번역**: 화면 아래, 마우스 옆, 늘 떠 있는 창 가운데 고릅니다. 한국어가 섞인 문장은 외국어 위에 올렸을 때만 번역합니다.
- **끌어서 번역**: 트레이 메뉴나 직접 정한 단축키로 시작해 영역을 끌면 바로 번역합니다.
- **입력 번역**: `오른쪽 Ctrl + /`로 창을 띄워 글을 적고 `Ctrl + Enter`를 누르면 쓰던 입력창에 번역문이 들어갑니다.
- **언어별 색**: 여러 언어가 섞인 글은 번역본에서 언어마다 다른 색으로 보여줍니다.
- **번역보조**: 낱말을 여러 개 담은 파일을 켜고 끄며, 켠 파일의 낱말은 정해 둔 말로 번역합니다. 파일로 내보내고 가져올 수 있습니다. 게임·채팅 말투 묶음이 들어 있습니다.
- **다른 모델로 번역**: 떠 있는 번역을 다른 모델의 번역과 견주어 봅니다.
- **번역 기록**: 언어별로, 자동번역과 수정번역을 나눠 이 PC에만 저장합니다. 끌 수 있습니다.
- **업데이트 확인**: 앱을 켤 때 하루 한 번, 또는 설정 창과 트레이 메뉴에서 누를 때 확인하고, 물어본 뒤에 설치합니다.
- **움직이는 화면**: 영상이나 게임처럼 배경이 움직여도 글자가 제자리에 있으면 번역합니다. 글자까지 움직이면 번역하지 않습니다.
- **번역하지 않을 앱**, **단축키**, **컴퓨터 부팅과 동시에 실행** 설정

## 직접 만들기

Windows에 들어 있는 .NET Framework 컴파일러만 있으면 됩니다.

```
build.cmd         앱 만들기
build-setup.cmd   앱과 설치 파일(installer\HoverTranslate-Setup.exe) 만들기
```

새 버전을 낼 때는 `Version.cs`의 번호를 올린 뒤 `build-setup.cmd`를 실행하고, 나온 설치 파일을 `v1.0.1`처럼 같은 번호의 태그로 Releases에 올립니다. 파일 이름은 `HoverTranslate-Setup.exe` 그대로 둬야 앱이 새 버전을 찾습니다.

## 함께 쓰는 것들

| 이름 | 쓰임 | 이용 조건 |
|---|---|---|
| [PaddleOCR PP-OCRv6](https://github.com/PaddlePaddle/PaddleOCR) | 글자 인식 | Apache-2.0 |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) | 글자 인식 실행 | MIT |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) | 번역 모델 실행 (처음 켤 때 내려받음) | MIT |
| [Hy-MT3](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF) | 번역 모델 (처음 켤 때 내려받음) | 모델 페이지 참고 |
| TranslateGemma | 번역 모델 (고르면 내려받음) | [Gemma 이용 약관](https://gemma.ai/resources/terms/) |
