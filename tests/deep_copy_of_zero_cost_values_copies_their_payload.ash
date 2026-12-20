// expect: u3 u2 u1 x9
import Ashes.Internal
import Ashes.Text
import Ashes.IO
type UserId = UserId(Str)

let recursive build n =
    match n with
        | 0 -> []
        | _ -> UserId("u" + Ashes.Text.fromInt(n)) :: build(n - 1)

let recursive show xs =
    match xs with
        | [] -> ""
        | UserId(s) :: rest -> s + " " + show(rest)

let copy =
    3
    |> build
    |> Ashes.Internal.deepCopy

let one = Ashes.Internal.deepCopy(UserId("x" + Ashes.Text.fromInt(9)))
in
    match one with
        | UserId(s) -> Ashes.IO.print(show(copy) + s)
