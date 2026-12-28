// expect: 5 25 5000 3 28
// Each round of a loop matches a pair of closures out of two calls and applies both. One is a counted
// copy that shares what the closure inside it captured, a local function with a trait requirement
// among it, so it has no arena copy and waits on a list of the loop. The round's clean-up of the
// closures it matched comes before that list is released; a build that poisons freed cells ends in
// the clean-up otherwise.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let program (n: Int) =
    (let pad = Ashes.Text.fromInt(n)
    in
        let recursive joined acc xs =
            match xs with
                | [] ->
                    if pad == ""
                    then acc + acc
                    else acc
                | x :: rest -> joined(acc + x)(rest)
        in
            let made (n: Int) =
                let xs = build(n)([])
                in
                    given (u: Unit) -> joined("")(xs)
            in
                let marked (n: Int) =
                    let inner = made(n)
                    in
                        given (u: Unit) -> inner(Unit) + "+"
                in
                    let recursive both (i: Int) (acc: Int) =
                        if i == 0
                        then acc
                        else
                            match (marked(2), made(2)) with
                                | (a, b) -> both(i - 1)(acc + Ashes.Text.byteLength(a(Unit) + b(Unit)))
                    in
                        let recursive one (i: Int) (acc: Int) =
                            if i == 0
                            then acc
                            else
                                match (marked(i), i) with
                                    | (a, k) ->
                                        one(i - 1)(acc + Ashes.Text.byteLength(a(Unit)) + k)
                        in
                            Ashes.Text.join(" ")([0
                            |> both(1)
                            |> Ashes.Text.fromInt, 0
                            |> both(5)
                            |> Ashes.Text.fromInt, 0
                            |> both(1000)
                            |> Ashes.Text.fromInt, 0
                            |> one(1)
                            |> Ashes.Text.fromInt, Ashes.Text.fromInt(one(4)(4) - 0)]))

1
|> program
|> Ashes.IO.print
