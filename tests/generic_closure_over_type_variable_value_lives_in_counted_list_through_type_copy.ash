// expect: 47142 18893
// A closure a generic function returns over a type-variable value is stored in a list; the partial
// application routes to a type copy, so the list is reference-counted
type Box =
    | label: Str
    | weight: Int

let hold (x: a) (measure: a -> Int) =
    given (k: Int) -> k + measure(x)

let boxWeight (b: Box) = b.weight + Ashes.Text.byteLength(b.label)

let recursive build (n: Int) (acc: List(Int -> Int)) =
    if n == 0
    then acc
    else build(n - 1)(hold(Box(label = "box" + Ashes.Text.fromInt(n), weight = n))(boxWeight) :: acc)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let recursive apply (fs: List(Int -> Int)) (t: Int) =
    match fs with
        | [] -> t
        | f :: rest -> apply(rest)(t + f(1))

let fs = build(300)([])

let spent = noise(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(apply(fs)(0)) + " " + Ashes.Text.fromInt(spent))
