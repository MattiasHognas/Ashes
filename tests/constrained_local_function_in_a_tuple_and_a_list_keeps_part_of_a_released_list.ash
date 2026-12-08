// expect: 1042ab7 1040ab7
// A local constrained function capturing part of a released list, stored in a tuple value and a list value read after other allocations
let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                let fs = [pairUp]
                in
                    let spent = noise(1000)([])
                    in
                        let viaTuple =
                            match p with
                                | (f, n) ->
                                    match f(n + 20) with
                                        | (v, t) -> Ashes.Text.fromInt(v + spent) + t
                        in
                            let viaList =
                                match fs with
                                    | g :: _ ->
                                        match g(20) with
                                            | (v, t) -> Ashes.Text.fromInt(v + spent) + t
                                    | [] -> "none"
                            in viaTuple + " " + viaList)

["ab" + Ashes.Text.fromInt(7), "cd"]
|> run
|> Ashes.IO.print
