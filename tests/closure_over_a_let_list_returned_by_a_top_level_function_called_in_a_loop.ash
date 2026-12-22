// expect: 588895
// A top-level function returns a closure over a let list it builds; a loop calls it 100,000
// times and runs each closure once.
let run (k: Int) =
    (let xs = [Ashes.Text.fromInt(k), "used!"]
    in
        let f =
            given (u: Int) ->
                match xs with
                    | a :: _ -> a + Ashes.Text.fromInt(u)
                    | [] -> ""
        in f)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.byteLength(run(i)(1)))

0
|> loop(100000)
|> Ashes.Text.fromInt
|> Ashes.IO.print
