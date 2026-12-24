// expect: 4000,7 5.0 k2
// `asCell` matches a text out of a list a local function made (`entriesOf`, which captures a text
// itself, so its result is copied by the caller) and passes it on inside a cell. The cell's
// reference to the text is released when `asCell` returns its own copy, whether the answer is the
// cell, a number or the text.
type Ex =
    | Var(Str)
    | Lit(Int)

let recursive active (name: Str) (entries: List((Str, Str))) =
    match entries with
        | [] -> None
        | (key, binding) :: rest ->
            if key == name
            then Some(binding)
            else active(name)(rest)

let paired (e: Ex) (n: Int) = (n, e)

let sizeOf (e: Ex) =
    match e with
        | Var(s) -> Ashes.Text.byteLength(s)
        | Lit(i) -> i

let measured (tag: Str) (rounds: Int) =
    (let entriesOf (k: Int) = [("a", "x" + tag), ("b", tag + Ashes.Text.fromInt(k))]
    in
        let asCell make (k: Int) =
            match k
            |> entriesOf
            |> active("b") with
                | Some(binding) ->
                    match make(Var(binding))(k) with
                        | (_, cell) -> cell
                | None -> Lit(0)
        in
            let asHalf make (k: Int) =
                match k
                |> entriesOf
                |> active("b") with
                    | Some(binding) ->
                        match make(Var(binding))(k) with
                            | (n, _) ->
                                if n > 1
                                then 1.5
                                else 0.5
                    | None -> 0.0
            in
                let asName make (k: Int) =
                    match k
                    |> entriesOf
                    |> active("b") with
                        | Some(binding) ->
                            match make(Var(binding))(k) with
                                | (_, Var(s)) -> s
                                | (_, Lit(_)) -> "none"
                        | None -> "none"
                in
                    let recursive cells (n: Int) (last: Ex) (acc: Int) =
                        if n == 0
                        then acc
                        else
                            cells(n - 1)(asCell(paired)(n % 10))(acc + sizeOf(last))
                    in
                        let recursive halves (n: Int) (acc: Float) =
                            if n == 0
                            then acc
                            else halves(n - 1)(acc + asHalf(paired)(n))
                        in
                            let recursive names (n: Int) (last: Str) =
                                if n == 0
                                then last
                                else
                                    n + 1
                                    |> asName(paired)
                                    |> names(n - 1)
                            in (cells(rounds)(Lit(2))(0), halves(4)(0.0), names(rounds)("start")))

Ashes.IO.print(match (measured("k")(2000), measured("name")(2)) with
    | ((many, half, name), (few, _, _)) -> Ashes.Text.fromInt(many) + "," + Ashes.Text.fromInt(few) + " " + Ashes.Text.fromFloat(half) + " " + name)
