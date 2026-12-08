// expect: 15 26
// A post captures a closure a generic function returned over a type-variable value
capability Ask =
    | ask : Int -> Int

type Box =
    | label: Str
    | weight: Int

let hold (x: a) (measure: a -> Int) =
    given (k: Int) -> k + measure(x)

let boxWeight (b: Box) = b.weight + Ashes.Text.byteLength(b.label)

let run (k: Int) =
    handle Ask.ask(k) with
        | Ask.ask(u) ->
            let f = hold(Box(label = "box" + Ashes.Text.fromInt(u), weight = u))(boxWeight)
            in
                let r = resume(u * 10)
                in f(r)

Ashes.IO.print(Ashes.Text.fromInt(run(1)) + " " + Ashes.Text.fromInt(run(2)))
