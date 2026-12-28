// expect: t15t2,t3l 3772 1090 1090
// A function takes a record holding a closure and answers it with the closure replaced, or as it is.
// It works on an owned copy of a record its caller keeps, and releases that copy behind the result,
// whether the closure comes from another record, the record is a part of a larger one, or the arm
// answers the argument itself.
type Fn =
    | call: Int -> Str
    | label: Str

type Two =
    | first: Fn
    | second: Str -> Str
    | tag: Str

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 5 == 0
    then []
    else [tx(i), tx(i + 1), tx(i + 2)]

let step i (st: Fn) =
    match ls(i) with
        | s :: js ->
            let x =
                Fn(call = given (k) -> s + Ashes.Text.fromInt(k) + Ashes.Text.join(",")(js), label = s)
            in st with call = x.call
        | [] -> st

let nested i (two: Two) =
    if i % 3 == 0
    then two
    else two with first = step(i)(two.first)

let fresh i =
    Fn(call = given (k) -> "z" + tx(k), label = tx(i))

let recursive steps i n acc =
    if i == n
    then acc
    else
        let one =
            i
            |> fresh
            |> step(i)
        in
            steps(i + 1)(n)(acc + Ashes.Text.byteLength(one.call(i)))

let recursive parts i n acc =
    if i == n
    then acc
    else
        let one =
            i
            |> fresh
            |> step(i)
        in
            let two =
                nested(i)(Two(first = one, second = given (u) -> u + tx(i), tag = tx(i)))
            in parts(i + 1)(n)(acc + Ashes.Text.byteLength(two.tag))

let recursive wholes i n acc =
    if i == n
    then acc
    else
        let two =
            nested(i)(Two(first = fresh(i), second = given (u) -> u + tx(i), tag = tx(i)))
        in wholes(i + 1)(n)(acc + Ashes.Text.byteLength(two.tag))

let f =
    step(1)(Fn(call = given (k) -> "z", label = "l"))

let counts = [steps(0)(300)(0), parts(0)(300)(0), wholes(0)(300)(0)]

let recursive line xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> line(rest)(acc + " " + Ashes.Text.fromInt(x))

Ashes.IO.print(f.call(5) + f.label + line(counts)(""))
