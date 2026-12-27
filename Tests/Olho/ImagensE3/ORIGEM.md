# Dados de teste do Olho

As cinco fotografias de teste são as distribuídas pelo projeto MediaPipe no [bucket de dados de teste](https://storage.googleapis.com/mediapipe-assets/). Os nomes e os casos de teste de referência constam no [checkout MediaPipe b739e20](https://github.com/google-ai-edge/mediapipe/blob/b739e20a71894cd85f95b194ffcc072b940a7501/mediapipe/tasks/python/test/vision/hand_landmarker_test.py). As imagens integram somente a suíte, em `Tests/Olho`.

As marcações da ponta do indicador em `OnnxChecks.cs` foram obtidas por inspeção visual das fotografias, em pixels de origem. As posições derivadas aplicam à referência a mesma transformação usada para desenhar a fotografia na cena. Os dois quadros negativos geométricos são gerados em memória.

| Arquivo | SHA-256 |
|---|---|
| `pointing_up.jpg` | `ecf8ca2611d08fa25948a4fc10710af9120e88243a54da6356bacea17ff3e36e` |
| `pointing_up_rotated.jpg` | `50ff66f50281207072a038e5bb6648c43f4aacbfb8204a4d2591868756aaeff1` |
| `victory.jpg` | `84cb8853e3df614e0cb5c93a25e3e2f38ea5e4f92fd428ee7d867ed3479d5764` |
| `right_hands.jpg` | `4b5134daa4cb60465535239535f9f74c2842aba3aa5fd30bf04ef5678f93d87f` |
| `cats_and_dogs.jpg` | `a2eaa7ad3a1aae4e623dd362a5f737e8a88d122597ecd1a02b3e1444db56df9c` |
