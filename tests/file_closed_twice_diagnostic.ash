// expect-compile-error: ASH007
import Ashes.IO
import Ashes.IO.File
match Ashes.IO.File.open("/etc/hostname") with
    | Error(m) -> Ashes.IO.print(m)
    | Ok(f) ->
        let a = Ashes.IO.File.close(f)
        in
            let b = Ashes.IO.File.close(f)
            in Ashes.IO.print("twice")
