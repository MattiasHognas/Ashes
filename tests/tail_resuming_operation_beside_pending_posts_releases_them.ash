// expect: 129642
// While posts are pending, a second operation of the same handle resumes in tail position and
// leaves none; every post runs at the fold and is released there.
capability Steps =
    | step : Int -> Int
    | peek : Unit -> Int

let recursive work (n: Int) (acc: Int) =
    if n == 0
    then acc
    else work(n - 1)(acc + Steps.step(n) + Steps.peek(Unit))

let run (k: Int) =
    handle work(k)(0) with
        | Steps.step(n) ->
            let label = "step-" + Ashes.Text.fromInt(n)
            in
                let r = resume(n)
                in r + Ashes.Text.byteLength(label)
        | Steps.peek(_) -> resume(1)

500
|> run
|> Ashes.Text.fromInt
|> Ashes.IO.print
