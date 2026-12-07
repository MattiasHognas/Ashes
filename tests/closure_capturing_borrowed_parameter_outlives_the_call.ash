// expect: 2592 18893
// A closure capturing its function's borrowed parameter outlives the call; the caller drops the argument
let measure (label: Str) =
    given (k: Int) -> k + Ashes.Text.byteLength(label)

let recursive build (n: Int) (acc: List(Int -> Int)) =
    if n == 0
    then acc
    else
        let label = "label" + Ashes.Text.fromInt(n)
        in build(n - 1)(measure(label) :: acc)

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
