// expect: 2
// One arm hands the table on under a let-bound name (`let nextInts = knownInts`) and the other replaces
// it with a helper's reference-counted result. The let-bound name is the parameter handed on as
// itself, so the table is placed on the reference-counted heap and each replaced table is released
// at the back edge. Classified as an unknown rebuild, the table stayed in the arena and every table
// the helper built was left behind.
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
                let nextInts = knownInts
                in reduceLoop(tail)(nextInts)
            else
                knownInts
                |> setInt(inst)(inst)
                |> reduceLoop(tail)

[]
|> reduceLoop([1, 2, 3, 4])
|> Ashes.Text.fromInt
|> Ashes.IO.print
