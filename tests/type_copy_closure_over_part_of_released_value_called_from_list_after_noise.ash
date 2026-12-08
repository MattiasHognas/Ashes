// expect: 691 1000
// A closure a generic function returns over a part of a fresh value outlives the value's release
type Box =
    | label: Str
    | weight: Int

let hold (x: a) (measure: a -> Int) =
    given (k: Int) -> k + measure(x)

let boxWeight (b: Box) = b.weight + Ashes.Text.byteLength(b.label)

let recursive boxes (n: Int) (acc: List(Box)) =
    if n == 0
    then acc
    else boxes(n - 1)(Box(label = "box" + Ashes.Text.fromInt(n), weight = n) :: acc)

let firstOf (n: Int) =
    match boxes(n)([]) with
        | [] -> hold(Box(label = "none", weight = 0))(boxWeight)
        | b :: _ -> hold(b)(boxWeight)

let strLength (s: Str) = Ashes.Text.byteLength(s)

let labelOf (n: Int) =
    (let b = Box(label = "label" + Ashes.Text.fromInt(n), weight = n)
    in hold(b.label)(strLength))

let recursive build (n: Int) (acc: List(Int -> Int)) =
    if n == 0
    then acc
    else build(n - 1)(firstOf(n + 2) :: labelOf(n) :: acc)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let recursive apply (fs: List(Int -> Int)) (t: Int) =
    match fs with
        | [] -> t
        | f :: rest -> apply(rest)(t + f(1))

let fs = build(50)([])

let spent = noise(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(apply(fs)(0)) + " " + Ashes.Text.fromInt(spent))
