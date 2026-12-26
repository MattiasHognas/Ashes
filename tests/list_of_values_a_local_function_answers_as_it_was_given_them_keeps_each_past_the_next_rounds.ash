// expect: used! 6t:a6;5t:a5;4t:a4;3t:a3;2t:a2;1t:a1;0t:a0 | 4t:a4;f;2t:a2;f;0t:a0 | 1999t:a1999 | f 1001000 | 1000
// A loop conses onto its accumulator what a function answers of the value it is given: the value
// itself (`keepArg r n = r`). The value is a cell of a type with a function field, handed over by
// the call that made it, and the answer is that cell with no word that it was handed over. The
// functions are local, beside a closure whose type keeps function types out of counted data. The
// value lives as long as the list that holds it, also past a round that answers another one, and
// is released round by round where the answer is the loop's state.
type R =
    | Name(Str)
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let program (seed: Int) =
    (let thunk f x =
        given (_u) -> f(x)
    in
        let usedThunk =
            thunk(given (s: Str) -> s + "!")("used")
        in
            let recursive churn n acc =
                if n == 0
                then acc
                else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)
            in
                let show a =
                    match a with
                        | Name(s) -> s
                        | Fn(f) -> "f"
                        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
                in
                    let own n =
                        let r = Two(Ashes.Text.fromInt(n) + "t")(["a" + Ashes.Text.fromInt(n)])
                        in
                            let f =
                                given (v) -> r
                            in f(0)
                    in
                        let ownOrFn n =
                            if n % 2 == 1
                            then
                                Fn(given (x) -> x + n)
                            else own(n)
                        in
                            let keepArg r n = r
                            in
                                let recursive collectBoth (i: Int) (n: Int) acc =
                                    if i == n
                                    then acc
                                    else
                                        collectBoth(i + 1)(n)(keepArg(ownOrFn(i))(i % 13) :: acc)
                                in
                                    let recursive collectOwn (i: Int) (n: Int) acc =
                                        if i == n
                                        then acc
                                        else
                                            collectOwn(i + 1)(n)(keepArg(own(i))(i % 13) :: acc)
                                    in
                                        let recursive last (i: Int) (n: Int) state =
                                            if i == n
                                            then state
                                            else
                                                i % 13
                                                |> keepArg(own(i))
                                                |> last(i + 1)(n)
                                        in
                                            let recursive total (i: Int) (n: Int) (sum: Int) state =
                                                if i == n
                                                then show(state) + " " + Ashes.Text.fromInt(sum)
                                                else
                                                    match state with
                                                        | Fn(f) ->
                                                            i
                                                            |> keepArg(Fn(given (x) -> x + i))
                                                            |> total(i + 1)(n)(sum + f(0))
                                                        | _ -> total(i + 1)(n)(sum)(state)
                                            in
                                                let xs = collectOwn(0)(7)([])
                                                in
                                                    let ys = collectBoth(0)(5)([])
                                                    in
                                                        let z = last(0)(2000)(Name("none"))
                                                        in
                                                            let junk = churn(1000)([])
                                                            in
                                                                let all vs =
                                                                    vs
                                                                    |> Ashes.Collection.List.map(show)
                                                                    |> Ashes.Text.join(";")
                                                                in
                                                                    usedThunk(0) + " " + all(xs) + " | " + all(ys) + " | " + show(z) + " | " + total(0)(1002)(0)(Fn(given (x) -> x + 500500)) + " | " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

1
|> program
|> Ashes.IO.print
