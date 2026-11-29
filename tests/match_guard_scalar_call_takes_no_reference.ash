// expect: 1
// A match arm's guard reads the part the arm hands on (`Some(si) when length(si) >= 0 -> si`). The
// guard's call returns a scalar and passes no adoption flag, so it cannot keep the part and the
// part is read without a reference of its own; a duplicate taken for the call was never released,
// and every guarded part leaked.
let recursive setInt (key: Int) (value: Int) entries =
    match entries with
        | [] -> [(key, value)]
        | (k, v) :: tail ->
            if k == key
            then (key, value) :: tail
            else (k, v) :: setInt(key)(value)(tail)

let recursive lookup (key: Int) (entries: List((Int, List((Int, Int))))) =
    match entries with
        | [] -> None
        | (k, v) :: tail ->
            if k == key
            then Some(v)
            else lookup(key)(tail)

let recursive reduceLoop insts saved knownInts =
    match insts with
        | [] -> Ashes.Collection.List.length(knownInts)
        | inst :: tail ->
            if inst == 3
            then
                let nextInts =
                    match lookup(inst)(saved) with
                        | Some(si) when Ashes.Collection.List.length(si) >= 0 -> si
                        | _ -> []
                in reduceLoop(tail)(saved)(nextInts)
            else
                if inst == 2
                then reduceLoop(tail)((3, knownInts) :: saved)(knownInts)
                else
                    knownInts
                    |> setInt(inst)(inst)
                    |> reduceLoop(tail)(saved)

[]
|> reduceLoop([1, 2, 3])([])
|> Ashes.Text.fromInt
|> Ashes.IO.print
