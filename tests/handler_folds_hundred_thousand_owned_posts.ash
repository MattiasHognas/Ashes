// expect: 10000100000
// One handle folds a hundred thousand posts, each capturing its operation argument, while the
// performing loop builds a fresh string per operation.
capability Tick =
    | tick : Int -> Int

let recursive work (n: Int) (acc: Int) =
    if n == 0
    then acc
    else work(n - 1)(acc + Tick.tick(Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)) * 0 + n))

let run (k: Int) =
    handle work(k)(0) with
        | Tick.tick(n) ->
            let r = resume(n)
            in r + n

100000
|> run
|> Ashes.Text.fromInt
|> Ashes.IO.print
