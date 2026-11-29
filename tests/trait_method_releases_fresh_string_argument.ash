// expect: "2"|2|"1"|1|
import Ashes.Trait
trait Keep(a) =
    | keep : a -> a

implement Keep(Str) =
    | keep =
        given (s) -> s

let render (n: Int) = Show.show(n)

let recursive rounds count acc =
    if count == 0
    then acc
    else
        rounds(count - 1)(acc + Show.show(render(count)) + "|" + Keep.keep(render(count)) + "|")

""
|> rounds(2)
|> Ashes.IO.print
