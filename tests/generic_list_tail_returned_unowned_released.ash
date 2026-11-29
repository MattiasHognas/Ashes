// expect: 490
// A generic list function returning a part of its argument in one arm (the tail after the removed
// element) hands it to the caller unowned, as stage 0 does: the caller copies the result out of the
// arena, so a retain taken for the part would never be released.
let recursive removeAt items first =
    match items with
        | [] -> []
        | head :: rest ->
            if first == 0
            then rest
            else head :: removeAt(rest)(first - 1)

let recursive make (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else make(n - 1)(n :: acc)

let recursive countAll (items: List(Int)) (n: Int) =
    match items with
        | [] -> n
        | _ :: rest -> countAll(rest)(n + 1)

let recursive rounds (k: Int) (total: Int) =
    if k == 0
    then total
    else
        rounds(k - 1)(total + countAll(removeAt(make(50)([]))(3))(0))

0
|> rounds(10)
|> Ashes.IO.print
