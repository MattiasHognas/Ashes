// expect: 1
// One arm hands the table on through two let bindings (`let fallback = setInt(0)(0)([]) in let
// next = fallback`); the other replaces it with the helper's result. The chain names the helper's
// reference-counted result, so the table is placed on the reference-counted heap and every
// replaced table is released at the back edge. Classified by the first binding alone, the table
// stayed in the arena and each table the helper built was left behind.
let recursive setInt (key: Int) (value: Int) entries =
    match entries with
        | [] -> [(key, value)]
        | (k, v) :: tail ->
            if k == key
            then (key, value) :: tail
            else (k, v) :: setInt(key)(value)(tail)

let recursive reduceLoop insts knownInts =
    match insts with
        | [] -> Ashes.Collection.List.length(knownInts)
        | inst :: tail ->
            if inst > 2
            then
                let fallback = setInt(0)(0)([])
                in
                    let nextInts = fallback
                    in reduceLoop(tail)(nextInts)
            else
                knownInts
                |> setInt(inst)(inst)
                |> reduceLoop(tail)

[]
|> reduceLoop([1, 2, 3, 1, 4])
|> Ashes.Text.fromInt
|> Ashes.IO.print
