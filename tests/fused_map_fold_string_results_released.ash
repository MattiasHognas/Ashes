// expect: x!y!z!
import Ashes.Collection.List as list
let exclaim s = s + "!"

let concat a b = a + b

let joined xs =
    xs
    |> list.map(exclaim)
    |> list.foldLeft(concat)("")

let recursive rounds count =
    if count == 1
    then joined(["x", "y", "z"])
    else
        if Ashes.Text.length(joined(["a", "b", "c"])) == 6
        then rounds(count - 1)
        else "failed"

40
|> rounds
|> Ashes.IO.print
