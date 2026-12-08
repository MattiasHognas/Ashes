// expect: 60303
// A handler post owns a closure a type copy returned over a part of a fresh list
capability Ask =
    | ask : Int -> Int

type Box =
    | label: Str
    | weight: Int

let hold (x: a) (measure: a -> Int) =
    given (k: Int) -> k + measure(x)

let boxWeight (b: Box) = b.weight + Ashes.Text.byteLength(b.label)

let recursive boxes (n: Int) =
    if n == 0
    then []
    else Box(label = "box" + Ashes.Text.fromInt(n), weight = n) :: boxes(n - 1)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz") - 16)

let pick (u: Int) =
    match boxes(u + 2) with
        | [] -> hold(Box(label = "none", weight = 0))(boxWeight)
        | b :: _ -> hold(b)(boxWeight)

let run (k: Int) =
    handle Ask.ask(k) with
        | Ask.ask(u) ->
            let f = pick(u)
            in
                let r = resume(u * 10)
                in f(r + noise(1000)(0))

let recursive total (n: Int) (acc: Int) =
    if n == 0
    then acc
    else total(n - 1)(acc + run(n))

0
|> total(20)
|> Ashes.Text.fromInt
|> Ashes.IO.print
