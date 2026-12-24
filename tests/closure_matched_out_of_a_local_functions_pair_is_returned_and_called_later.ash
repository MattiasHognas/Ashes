// expect: 53 1967 23 2911 7 0 1000
// A local function returns the closure it matches out of the pair another local function made. The
// pair is handed over and released behind the result, and the closure in it is called after many
// further allocations, by itself, beside another one, from an arm of a choice and out of a loop.
// Every local function reads a text of the function around it.
type Action =
    | Action(Int -> Int)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let program (n: Int) =
    (let tag = Ashes.Text.fromInt(n)
    in
        let recursive lengths xs =
            match xs with
                | [] -> Ashes.Text.byteLength(tag)
                | h :: r -> Ashes.Text.byteLength(h) + lengths(r)
        in
            let make v =
                let names = churn(v)([])
                in
                    (Action(given (x) -> x + lengths(names) * 10), names)
            in
                let run v =
                    match make(v) with
                        | (Action(f), ns) -> f
                in
                    let runOr v other =
                        match make(v) with
                            | (Action(f), ns) ->
                                if v > 1
                                then f
                                else other
                    in
                        let recursive sum (i: Int) (acc: Int) =
                            if i == 0
                            then acc
                            else
                                sum(i - 1)(acc + run(i % 3)(1) - 1 - lengths(churn(i % 3)([])) * 10)
                        in
                            let kept = run(3)
                            in
                                let long = run(100)
                                in
                                    let chosen = runOr(2)(kept)
                                    in
                                        let refused =
                                            runOr(1)(given (x) -> x + 1)
                                        in
                                            let junk = churn(1000)([])
                                            in
                                                [kept(13), long(17) + kept(-10) - 10, chosen(-7), Ashes.Text.byteLength(Ashes.Text.join("")(junk)) + 18, refused(6), sum(1000)(0), Ashes.Collection.List.length(junk)])

1
|> program
|> Ashes.Collection.List.map(given (x) -> Ashes.Text.fromInt(x))
|> Ashes.Text.join(" ")
|> Ashes.IO.print
