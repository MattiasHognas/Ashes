// expect: 3 3
// Ashes.Byte.fromList copies the bytes of a list a call just produced and keeps no reference to it, so
// the list is released once the buffer is built, inside a function and at the top level alike.
import Ashes.Collection.List
let recursive rev2 xs acc =
    match xs with
        | [] -> acc
        | head :: tail -> rev2(tail)(head :: acc)

let f (u: Int) =
    []
    |> rev2([1u8, 2u8, 3u8])
    |> Ashes.Byte.fromList
    |> Ashes.Byte.length

let n = f(0)

let top =
    []
    |> rev2([4u8, 5u8, 6u8])
    |> Ashes.Byte.fromList
    |> Ashes.Byte.length

Ashes.IO.print(Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(top))
