// expect: -432000
// Two workers copy closures over the same functions' captures at the same time, each with its own
// record of what it has copied.
let make (seed: Int) =
    (let pad = Ashes.Text.fromInt(seed)
    in
        let h0 (x: Int) = x + Ashes.Text.byteLength(pad)
        in
            let h1 (x: Int) = h0(x) + 1
            in
                let h2 (x: Int) =
                    if x < 0
                    then h1(x)
                    else h0(x + 1)
                in
                    let h3 (x: Int) =
                        if x < 0
                        then h2(x)
                        else h1(x + 1)
                    in
                        let h4 (x: Int) =
                            if x < 0
                            then h3(x)
                            else h2(x + 1)
                        in
                            let recursive keep (i: Int) (acc: List(Int -> Int)) =
                                if i <= 0
                                then acc
                                else
                                    keep(i - 1)((given (x: Int) -> h4(x) + h3(x) + i) :: acc)
                            in keep(2000)([]))

let recursive total (fs: List(Int -> Int)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(3))

let recursive rounds (n: Int) (acc: Int) =
    if n <= 0
    then acc
    else
        match Ashes.Task.Parallel.both(given (_u) ->
            total(make(n))(0))(given (_u) ->
            total(make(n + 100))(0)) with
            | (a, b) -> rounds(n - 1)(acc + a - b)

0
|> rounds(200)
|> Ashes.Text.fromInt
|> Ashes.IO.print
